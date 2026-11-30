using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Logging;
using YongAnGame.ModuleLib.Components;
using YongAnGame.ModuleLib.Exceptions;
using YongAnGame.ModuleLib.Extensions;
using YongAnGame.ModuleLib.Interfaces.Configs;

namespace YongAnGame.ModuleLib.Features.Configs;

/// <summary>
/// <see cref="IConfigRepository"/> 的默认实现
/// </summary>
/// <remarks>
/// 使用 <see cref="IConfigSerializer"/> 处理实际的反序列化与序列化，
/// 自身只负责文件定位、缓存与哈希计算
/// <para>
/// 线程安全：使用 <see cref="ConcurrentDictionary{TKey, TValue}"/> 存储状态，查询路径无锁；
/// 会修改缓存的方法（<see cref="Add"/>、<see cref="Load(Type, Type, string, bool)"/>、
/// <see cref="Save(Type, string, object, bool)"/>、<see cref="Unload(Type, string)"/>）
/// 由同一把锁串行化，并发加载与卸载不会丢失更新
/// </para>
/// <para>
/// <c>itemId</c> 是配置文件名（不含扩展名），不能包含路径分隔符、卷标或非法文件名字符，
/// 也不能是 "." 或 ".."；<c>modId</c> 同理。直接传入非法值会抛
/// <see cref="ArgumentException"/>，而 <see cref="Load()"/> 扫描目录时会跳过这类文件名
/// </para>
/// <para>
/// 保存写入后会把配置同步进缓存并刷新 <see cref="Sha256"/> 记录，
/// 因此保存后无需再调用 <see cref="Load(Type, Type, string, bool)"/>
/// </para>
/// </remarks>
public partial class ConfigRepository(
    ILogger logger,
    IConfigOptions options,
    IConfigSerializer serializer,
    string modId)
    : IConfigRepository
{
    // 路径 → 文件哈希。并发加载时同一路径可能被多个线程读，TryAdd 保证只记一次
    private readonly ConcurrentDictionary<string, string> _configSha256s = new();

    // 分组类型 → (配置项 Id → 配置对象)
    private readonly ConcurrentDictionary<Type, ConcurrentDictionary<string, object>> _loadedConfigs = new();

    // 分组类型 → (配置项 Id → 文件路径)。卸载时据此定位并清理哈希
    private readonly ConcurrentDictionary<Type, ConcurrentDictionary<string, string>> _loadedPaths = new();

    // 分组类型 → (配置项类型, 是否根目录)
    private readonly ConcurrentDictionary<Type, (Type configType, bool isRoot)> _typeConfigs = new();

    // 所有修改缓存的操作共用同一把锁（Monitor），保证加载、保存与卸载不会交错；
    // 查询路径不取锁，可能看到旧表，但不会看到半初始化状态
    private readonly object _sync = new();

    // modId 参与目录拼接，构造时即校验，避免后续文件操作逃出 ModPath
    private readonly string _modId = ValidatePathSegment(modId, nameof(modId));

    /// <inheritdoc/>
    public IConfigSerializer Serializer { get; } = serializer;

    /// <inheritdoc/>
    public string Sha256
        => string.Join(",", _configSha256s.Values.Order(StringComparer.Ordinal)).Sha256Text();

    /// <inheritdoc/>
    public TConfig? GetValue<TType, TConfig>(string itemId)
    {
        TryGetValue<TType, TConfig>(itemId, out TConfig? obj);
        return obj;
    }

    /// <inheritdoc/>
    public bool TryGetValue<TType, TConfig>(string itemId, [NotNullWhen(true)] out TConfig? obj)
    {
        obj = default;
        if (_loadedConfigs.TryGetValue(typeof(TType), out ConcurrentDictionary<string, object>? table)
            && table.TryGetValue(itemId, out object? config)
            && config is TConfig t)
        {
            obj = t;
            return true;
        }
        return false;
    }

    /// <inheritdoc/>
    public IEnumerable<Id> GetAllId<T>()
    {
        Type type = typeof(T);
        if (!_loadedConfigs.TryGetValue(type, out ConcurrentDictionary<string, object>? table))
        {
            return [];
        }

        return table.Keys.Select(itemId => new Id(_modId, itemId));
    }

    /// <inheritdoc/>
    public IEnumerable<Type> GetAllConfigType() => _loadedConfigs.Keys;

    /// <inheritdoc/>
    public bool Load(Type classType, Type configType, string itemId, bool isRoot = false)
    {
        ArgumentNullException.ThrowIfNull(classType);
        ArgumentNullException.ThrowIfNull(configType);
        ValidateItemId(itemId);

        ConcurrentDictionary<string, object>? table;
        lock (_sync)
        {
            if (!_loadedConfigs.TryGetValue(classType, out table))
            {
                return false;
            }
        }

        string className = classType.Name[1..];
        LogLoadingConfig(logger, itemId, className);

        string? path = FindConfigPath(classType, itemId, isRoot);
        if (path is null)
        {
            LogInvalidConfigId(logger, itemId, className);
            return false;
        }

        string fileContent;
        try
        {
            fileContent = File.ReadAllText(path);
        }
        catch (IOException ex)
        {
            LogReadFileFailed(logger, ex, itemId, className, path);
            return false;
        }

        object? config;
        try
        {
            config = Serializer.Deserialize(fileContent, configType);
        }
        catch (SerializationException ex)
        {
            LogDeserializeFailed(logger, ex, itemId, className, path);
            return false;
        }

        if (config is null)
        {
            LogInvalidConfigData(logger, itemId, className);
            return false;
        }

        // 读取文件期间分组可能已被并发 Unload 替换；在锁内确认表仍是同一实例后再写入，
        // 避免加载结果落进被丢弃的旧表、出现“返回成功却查不到”的丢失更新
        lock (_sync)
        {
            if (!_loadedConfigs.TryGetValue(classType, out ConcurrentDictionary<string, object>? current)
                || !ReferenceEquals(current, table))
            {
                return false;
            }

            if (!table.TryAdd(itemId, config))
            {
                LogDuplicateRegistration(logger, itemId, className);
                return false;
            }

            // 记录 itemId → path，供卸载时清理哈希
            _loadedPaths
                .GetOrAdd(classType, static _ => new ConcurrentDictionary<string, string>())
                [itemId] = path;

            _configSha256s.TryAdd(path, fileContent.Sha256Text());
        }

        LogRegistrationCompleted(logger, itemId, className);
        return true;
    }

    /// <inheritdoc/>
    public bool Load<TClass, TConfig>(string itemId, bool isRoot = false)
        => Load(typeof(TClass), typeof(TConfig), itemId, isRoot);

    /// <inheritdoc/>
    public int Load()
    {
        int loaded = 0;
        foreach ((Type classType, (Type configType, bool isRoot)) in _typeConfigs)
        {
            // 按分组的 isRoot 语义选择扫描目录，与 FindConfigPath 保持一致
            string directory = GetConfigDirectory(classType, isRoot);
            if (!Directory.Exists(directory))
            {
                continue;
            }

            foreach (string path in Directory.EnumerateFiles(directory))
            {
                string extension = Path.GetExtension(path);
                if (!IsSupportedExtension(extension))
                {
                    continue;
                }

                string itemId = Path.GetFileNameWithoutExtension(path);
                if (!IsValidPathSegment(itemId))
                {
                    // 文件名不符合 itemId 约束时跳过，避免单个非法文件名中断整轮扫描
                    LogInvalidConfigId(logger, itemId, classType.Name[1..]);
                    continue;
                }

                if (_loadedConfigs.TryGetValue(classType, out ConcurrentDictionary<string, object>? table)
                    && table.ContainsKey(itemId))
                {
                    continue;
                }

                if (Load(classType, configType, itemId, isRoot))
                {
                    loaded++;
                }
            }
        }

        return loaded;
    }

    /// <inheritdoc/>
    public bool Add(Type classType, (Type configType, bool isRoot) config)
    {
        ArgumentNullException.ThrowIfNull(classType);

        lock (_sync)
        {
            if (!_typeConfigs.TryAdd(classType, config))
            {
                return false;
            }

            if (!_loadedConfigs.TryAdd(classType, new ConcurrentDictionary<string, object>()))
            {
                // 回滚第一步，避免注册表与缓存表出现半注册状态
                _typeConfigs.TryRemove(classType, out _);
                return false;
            }

            return true;
        }
    }

    /// <inheritdoc/>
    public bool Save(Type classType, string itemId, object config, bool isRoot = false)
    {
        ArgumentNullException.ThrowIfNull(classType);
        ArgumentNullException.ThrowIfNull(config);
        ValidateItemId(itemId);

        // 序列化与磁盘写入也在锁内：避免并发 Unload 在“写文件→更新缓存”之间替换分组表，
        // 也保证并发保存同一项时缓存与磁盘的最终状态一致
        lock (_sync)
        {
            string className = classType.Name[1..];

            if (!_typeConfigs.ContainsKey(classType))
            {
                LogSaveUnknownGroup(logger, itemId, className);
                return false;
            }

            string directory = GetConfigDirectory(classType, isRoot);
            if (!Directory.Exists(directory))
            {
                LogSaveDirectoryMissing(logger, itemId, className, directory);
                return false;
            }

            string? extension = ResolveSaveExtension(classType, itemId, isRoot);
            if (extension is null)
            {
                LogSaveExtensionMissing(logger, itemId, className);
                return false;
            }

            string path = Path.Combine(directory, itemId + extension);

            string content;
            try
            {
                content = Serializer.Serialize(config);
            }
            catch (SerializationException ex)
            {
                LogSerializeFailed(logger, ex, itemId, className, path);
                return false;
            }

            try
            {
                File.WriteAllText(path, content);
            }
            catch (IOException ex)
            {
                LogWriteFileFailed(logger, ex, itemId, className, path);
                return false;
            }

            // 保存前记录旧路径，路径变化时用于清理不再被引用的哈希
            string? oldPath = null;
            if (_loadedPaths.TryGetValue(classType, out ConcurrentDictionary<string, string>? paths)
                && paths.TryGetValue(itemId, out string? existing))
            {
                oldPath = existing;
            }

            // 同步缓存与路径记录
            _loadedConfigs
                .GetOrAdd(classType, static _ => new ConcurrentDictionary<string, object>())
                [itemId] = config;
            _loadedPaths
                .GetOrAdd(classType, static _ => new ConcurrentDictionary<string, string>())
                [itemId] = path;

            // 更新哈希记录
            _configSha256s[path] = content.Sha256Text();

            // 路径发生变化且旧路径不再被任何已加载项引用时，移除旧哈希
            if (oldPath is not null
                && !string.Equals(oldPath, path, StringComparison.Ordinal)
                && !IsPathReferenced(oldPath))
            {
                _configSha256s.TryRemove(oldPath, out _);
            }

            LogSaveCompleted(logger, itemId, className);
            return true;
        }
    }

    /// <inheritdoc/>
    public bool Save<TClass, TConfig>(string itemId, TConfig config, bool isRoot = false)
        => Save(typeof(TClass), itemId, config!, isRoot);

    /// <inheritdoc/>
    public int Save(Type classType)
    {
        ArgumentNullException.ThrowIfNull(classType);

        lock (_sync)
        {
            string className = classType.Name[1..];

            if (!_typeConfigs.TryGetValue(classType, out (Type configType, bool isRoot) info))
            {
                LogSaveUnknownGroup(logger, "(all)", className);
                return 0;
            }

            if (!_loadedConfigs.TryGetValue(classType, out ConcurrentDictionary<string, object>? table))
            {
                return 0;
            }

            int count = 0;
            foreach (KeyValuePair<string, object> pair in table)
            {
                if (Save(classType, pair.Key, pair.Value, info.isRoot))
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <inheritdoc/>
    public int Save<TClass>()
        => Save(typeof(TClass));

    /// <inheritdoc/>
    public int Save()
    {
        lock (_sync)
        {
            int count = 0;
            foreach (Type classType in _typeConfigs.Keys)
            {
                count += Save(classType);
            }

            return count;
        }
    }

    /// <inheritdoc/>
    public bool Unload(Type classType, string itemId)
    {
        ArgumentNullException.ThrowIfNull(classType);
        ValidateItemId(itemId);

        lock (_sync)
        {
            string className = classType.Name[1..];

            if (!_loadedConfigs.TryGetValue(classType, out ConcurrentDictionary<string, object>? table)
                || !table.TryRemove(itemId, out _))
            {
                LogConfigNotLoaded(logger, itemId, className);
                return false;
            }

            if (_loadedPaths.TryGetValue(classType, out ConcurrentDictionary<string, string>? paths)
                && paths.TryRemove(itemId, out string? path)
                && !IsPathReferenced(path))
            {
                _configSha256s.TryRemove(path, out _);
            }

            LogConfigUnloaded(logger, itemId, className);
            return true;
        }
    }

    /// <inheritdoc/>
    public bool Unload<TClass>(string itemId)
        => Unload(typeof(TClass), itemId);

    /// <inheritdoc/>
    public int Unload(Type classType)
    {
        ArgumentNullException.ThrowIfNull(classType);

        lock (_sync)
        {
            string className = classType.Name[1..];

            if (!_loadedConfigs.TryGetValue(classType, out ConcurrentDictionary<string, object>? table))
            {
                LogUnloadUnknownGroup(logger, className);
                return 0;
            }

            int count = table.Count;

            // 替换为空表，保留分组注册，后续可再次 Load
            _loadedConfigs[classType] = new ConcurrentDictionary<string, object>();

            if (_loadedPaths.TryRemove(classType, out ConcurrentDictionary<string, string>? paths))
            {
                foreach (string path in paths.Values)
                {
                    if (!IsPathReferenced(path))
                    {
                        _configSha256s.TryRemove(path, out _);
                    }
                }
            }

            LogConfigGroupUnloaded(logger, className, count);
            return count;
        }
    }

    /// <inheritdoc/>
    public int Unload<TClass>()
        => Unload(typeof(TClass));

    /// <inheritdoc/>
    public int Unload()
    {
        lock (_sync)
        {
            int count = 0;
            foreach (Type classType in _typeConfigs.Keys)
            {
                if (_loadedConfigs.TryGetValue(classType, out ConcurrentDictionary<string, object>? table))
                {
                    count += table.Count;
                    _loadedConfigs[classType] = new ConcurrentDictionary<string, object>();
                }
            }

            _loadedPaths.Clear();
            _configSha256s.Clear();
            LogAllConfigsUnloaded(logger, count);
            return count;
        }
    }

    /// <summary>
    /// 判断某个路径是否仍被其他已加载配置项引用
    /// </summary>
    /// <remarks>
    /// 根目录配置（<c>isRoot = true</c>）下，不同分组可能共享同一文件路径。
    /// 卸载时不能直接删除哈希，需确认无其他引用
    /// </remarks>
    private bool IsPathReferenced(string path)
    {
        foreach (ConcurrentDictionary<string, string> paths in _loadedPaths.Values)
        {
            foreach (string candidate in paths.Values)
            {
                if (string.Equals(candidate, path, StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }
        return false;
    }

    /// <summary>
    /// 按反序列化器支持的扩展名查找配置文件
    /// </summary>
    private string? FindConfigPath(Type classType, string itemId, bool isRoot)
    {
        string directory = GetConfigDirectory(classType, isRoot);

        foreach (string extension in Serializer.Extensions)
        {
            string candidate = Path.Combine(directory, itemId + extension);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }
        return null;
    }

    /// <summary>
    /// 获取分组对应的配置目录
    /// </summary>
    /// <param name="classType">配置分组类型</param>
    /// <param name="isRoot">是否使用 MOD 根目录</param>
    private string GetConfigDirectory(Type classType, bool isRoot)
        => isRoot
            ? Path.Combine(options.ModPath, _modId)
            : Path.Combine(options.ModPath, _modId, classType.Name[1..]);

    /// <summary>
    /// 确定保存时使用的文件扩展名
    /// </summary>
    /// <remarks>
    /// 优先级：已加载路径的扩展名 → 目录中已存在文件的扩展名 →
    /// <see cref="IConfigSerializer.Extensions"/> 声明的第一个扩展名。
    /// 序列化器未声明任何扩展名时返回 <see langword="null"/>
    /// </remarks>
    private string? ResolveSaveExtension(Type classType, string itemId, bool isRoot)
    {
        if (_loadedPaths.TryGetValue(classType, out ConcurrentDictionary<string, string>? paths)
            && paths.TryGetValue(itemId, out string? existingPath))
        {
            string existingExtension = Path.GetExtension(existingPath);
            if (!string.IsNullOrEmpty(existingExtension))
            {
                return existingExtension;
            }
        }

        string directory = GetConfigDirectory(classType, isRoot);
        foreach (string extension in Serializer.Extensions)
        {
            string candidate = Path.Combine(directory, itemId + extension);
            if (File.Exists(candidate))
            {
                return extension;
            }
        }

        // 序列化器可能未声明任何扩展名，此时无法确定文件名，交由调用方按缺失处理
        return Serializer.Extensions.Count > 0 ? Serializer.Extensions[0] : null;
    }

    /// <summary>
    /// 判断扩展名是否被当前序列化器支持
    /// </summary>
    private bool IsSupportedExtension(string extension)
        => Serializer.Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 校验 <c>itemId</c> 可作为配置文件名，防止路径逃出分组目录
    /// </summary>
    /// <exception cref="ArgumentException">
    /// <paramref name="itemId"/> 为 null、空白或包含路径分隔符 / 非法文件名字符
    /// </exception>
    private static string ValidateItemId(string itemId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(itemId);
        if (!IsValidPathSegment(itemId))
        {
            throw new ArgumentException(
                "配置项 Id 不能包含路径分隔符、卷标或非法文件名字符，也不能是 \".\" 或 \"..\"。",
                nameof(itemId));
        }

        return itemId;
    }

    /// <summary>
    /// 校验模组 ID 可作为单级目录名
    /// </summary>
    private static string ValidatePathSegment(string value, string paramName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, paramName);
        if (!IsValidPathSegment(value))
        {
            throw new ArgumentException(
                "模组 ID 不能包含路径分隔符、卷标或非法文件名字符，也不能是 \".\" 或 \"..\"。",
                paramName);
        }

        return value;
    }

    /// <summary>
    /// 判断字符串是否是可安全拼接的单级路径片段
    /// </summary>
    private static bool IsValidPathSegment(string value)
    {
        if (string.IsNullOrWhiteSpace(value)
            || value is "." or ".."
            || Path.IsPathRooted(value))
        {
            return false;
        }

        // GetInvalidFileNameChars 在不同平台上内容不同，这里额外拒绝两种目录分隔符与卷标，
        // 保证在 Linux 上生成的配置目录也能被 Windows 安全读取
        return value.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
            && value.IndexOf('/') < 0
            && value.IndexOf('\\') < 0
            && value.IndexOf(':') < 0;
    }
}
