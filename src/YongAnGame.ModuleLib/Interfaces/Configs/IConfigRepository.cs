using System.Diagnostics.CodeAnalysis;
using YongAnGame.ModuleLib.Components;

namespace YongAnGame.ModuleLib.Interfaces.Configs;

/// <summary>
/// 按类型分组的配置仓储，从 MOD 目录读取并缓存配置
/// </summary>
/// <remarks>
/// 配置格式由 <see cref="Serializer"/> 决定，具体文件扩展名由该序列化器声明
/// 同一配置项只加载一次，重复加载会被跳过
/// <para>
/// 线程安全：所有成员均可并发调用。
/// 实现内部使用 <see cref="System.Collections.Concurrent.ConcurrentDictionary{TKey, TValue}"/>
/// 保存状态，查询路径无锁；会修改缓存的操作由同一把锁串行化，
/// 因此并发加载、保存与卸载不会丢失更新
/// </para>
/// <para>
/// <c>itemId</c> 是配置文件名（不含扩展名），不能包含路径分隔符、卷标或非法文件名字符，
/// 也不能是 "." 或 ".."；<c>modId</c> 同理
/// </para>
/// <para>
/// 典型生命周期：启动阶段并发调用 <see cref="Add"/> 与 <see cref="Load()"/>，
/// 运行阶段只调用 <see cref="GetValue{TType, TConfig}"/>、
/// <see cref="TryGetValue{TType, TConfig}"/> 等查询方法；
/// 需要热重载时按需调用 <see cref="Unload(Type, string)"/> 后重新 <see cref="Load(Type, Type, string, bool)"/>；
/// 需要把内存中的修改落盘时调用 <see cref="Save{TClass, TConfig}(string, TConfig, bool)"/> 系列方法
/// </para>
/// <para>
/// 保存与加载共用同一套路径规则：<c>isRoot</c> 为 <see langword="true"/> 时对应 MOD 根目录下的文件，
/// 否则对应分组子目录下的文件；保存只对已注册分组生效，未注册分组返回失败
/// </para>
/// <para>
/// 单条加载/卸载/保存返回 <see cref="bool"/> 表示该次操作是否发生变更；
/// 批量与分组级成员返回 <see cref="int"/> 表示本次成功处理的配置项数量，返回 0 即表示未发生任何变更
/// </para>
/// </remarks>
public interface IConfigRepository
{
    /// <summary>
    /// 当前使用的配置序列化器
    /// </summary>
    /// <remarks>
    /// 线程安全：可并发读取
    /// <para>
    /// 该序列化器同时用于加载时的反序列化与保存时的序列化；
    /// 若其不支持写入，所有保存操作将返回失败并记录 Warning
    /// </para>
    /// </remarks>
    IConfigSerializer Serializer { get; }

    /// <summary>
    /// 所有已加载配置文件内容的整体哈希
    /// </summary>
    /// <remarks>
    /// 将所有文件的 SHA256 排序后拼接再取哈希，与文件加载顺序无关
    /// <para>
    /// 并发加载或卸载期间读取时，反映的是“调用瞬间”的哈希集合，
    /// 不保证对应某一完整时刻；加载/卸载完成后读取即为稳定值
    /// </para>
    /// <para>
    /// 保存成功后对应文件的哈希记录会被更新；若该文件此前未被加载过则新增记录，
    /// 因此保存同样会影响本属性的值
    /// </para>
    /// </remarks>
    string Sha256 { get; }

    /// <summary>
    /// 注册一个配置分组及其读取方式
    /// </summary>
    /// <param name="classType">配置分组类型</param>
    /// <param name="config">反序列化目标类型与是否为根目录模式</param>
    /// <returns>注册成功返回 <see langword="true"/>，分组已存在返回 <see langword="false"/></returns>
    /// <remarks>
    /// 线程安全：可并发调用，重复注册同一分组时只有一个线程成功
    /// <para>
    /// 注册仅声明分组的存在和读取方式，不触发实际加载
    /// </para>
    /// <para>
    /// 未注册的分组无法进行加载与保存，调用相关方法会返回失败
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="classType"/> 为 null</exception>
    bool Add(Type classType, (Type configType, bool isRoot) config);

    /// <summary>
    /// 获取指定配置分组下所有已加载项的 Id
    /// </summary>
    /// <typeparam name="T">配置分组类型</typeparam>
    /// <returns>Id 序列；分组未注册或无已加载项时返回空序列</returns>
    /// <remarks>
    /// 线程安全：可并发调用
    /// <para>
    /// 返回的是调用瞬间的快照视图，之后的加载或卸载不会反映在本次结果中
    /// </para>
    /// </remarks>
    IEnumerable<Id> GetAllId<T>();

    /// <summary>
    /// 获取所有已注册的配置分组类型
    /// </summary>
    /// <returns>分组类型序列；无注册时返回空序列</returns>
    /// <remarks>
    /// 线程安全：可并发调用，返回调用瞬间的快照视图
    /// </remarks>
    IEnumerable<Type> GetAllConfigType();

    /// <summary>
    /// 获取指定配置分组下、指定 Id 的配置
    /// </summary>
    /// <typeparam name="TType">配置分组类型</typeparam>
    /// <typeparam name="TConfig">配置类型</typeparam>
    /// <param name="itemId">配置项的 Id</param>
    /// <returns>找到时返回配置对象，否则返回 <see langword="null"/></returns>
    /// <remarks>
    /// 线程安全：可并发调用
    /// <para>
    /// 返回的是缓存中的对象引用，直接修改其成员会立即影响缓存内容，
    /// 但不会自动写回磁盘；需要落盘时请显式调用保存方法
    /// </para>
    /// </remarks>
    TConfig? GetValue<TType, TConfig>(string itemId);

    /// <summary>
    /// 尝试获取指定配置分组下、指定 Id 的配置
    /// </summary>
    /// <typeparam name="TType">配置分组类型</typeparam>
    /// <typeparam name="TConfig">配置类型</typeparam>
    /// <param name="itemId">配置项的 Id</param>
    /// <param name="obj">找到时为配置对象，否则为默认值</param>
    /// <returns>找到返回 <see langword="true"/>，否则返回 <see langword="false"/></returns>
    /// <remarks>
    /// 线程安全：可并发调用
    /// <para>
    /// 仅当缓存中存在该 Id 且其实际类型可赋给 <typeparamref name="TConfig"/> 时返回 true
    /// </para>
    /// </remarks>
    bool TryGetValue<TType, TConfig>(string itemId, [NotNullWhen(true)] out TConfig? obj);

    /// <summary>
    /// 扫描所有已注册分组对应的目录并加载其中所有配置
    /// </summary>
    /// <returns>本次成功加载的配置项数量；无新增项时返回 0</returns>
    /// <remarks>
    /// 分组目录不存在时静默跳过
    /// 仅加载扩展名与 <see cref="Serializer"/> 匹配的文件
    /// 已加载的配置项不会重复加载，也不计入返回值
    /// <para>
    /// 线程安全：可并发调用
    /// 遍历分组期间其他写操作不会阻塞；期间新增的分组可能不被本次加载
    /// </para>
    /// <para>
    /// 单个配置项加载失败只记录日志并跳过，不影响其余项的加载；
    /// 返回值仅统计成功加载的项，可能小于目录中实际匹配的文件数
    /// </para>
    /// </remarks>
    int Load();

    /// <summary>
    /// 加载单个配置文件
    /// </summary>
    /// <param name="classType">配置分组类型</param>
    /// <param name="configType">反序列化目标类型</param>
    /// <param name="itemId">配置项的 Id</param>
    /// <param name="isRoot">为 <see langword="true"/> 时从 MOD 根目录查找，否则从分组子目录查找</param>
    /// <returns>
    /// 加载成功返回 <see langword="true"/>；
    /// 分组未注册、文件缺失、读取失败或反序列化失败返回 <see langword="false"/>
    /// </returns>
    /// <remarks>
    /// 线程安全：可并发调用
    /// <para>
    /// 并发加载同一项时只有一个线程成功，其余返回 false 并记录 Warning；
    /// 若读取文件期间分组被并发卸载，本次加载同样返回 false，
    /// 不会把配置写入已被替换的缓存表
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentException">
    /// <paramref name="itemId"/> 为 null、空白或包含路径分隔符 / 非法文件名字符
    /// </exception>
    bool Load(Type classType, Type configType, string itemId, bool isRoot = false);

    /// <summary>
    /// 泛型版本的 <see cref="Load(Type, Type, string, bool)"/>
    /// </summary>
    /// <typeparam name="TClass">配置分组类型</typeparam>
    /// <typeparam name="TConfig">反序列化目标类型</typeparam>
    /// <param name="itemId">配置项的 Id</param>
    /// <param name="isRoot">为 <see langword="true"/> 时从 MOD 根目录查找，否则从分组子目录查找</param>
    /// <returns>
    /// 加载成功返回 <see langword="true"/>；
    /// 分组未注册、文件缺失、读取失败或反序列化失败返回 <see langword="false"/>
    /// </returns>
    /// <remarks>
    /// 线程安全：可并发调用
    /// </remarks>
    /// <exception cref="ArgumentException">
    /// <paramref name="itemId"/> 为 null、空白或包含路径分隔符 / 非法文件名字符
    /// </exception>
    bool Load<TClass, TConfig>(string itemId, bool isRoot = false);

    /// <summary>
    /// 将单个配置项序列化并写入其对应文件
    /// </summary>
    /// <param name="classType">配置分组类型，必须已通过 <see cref="Add"/> 注册</param>
    /// <param name="itemId">配置项的 Id，决定写入的文件名</param>
    /// <param name="config">要保存的配置对象，不能为 null</param>
    /// <param name="isRoot">为 <see langword="true"/> 时写入 MOD 根目录，否则写入分组子目录</param>
    /// <returns>写入成功返回 <see langword="true"/>；分组未注册、序列化失败或 IO 失败返回 <see langword="false"/></returns>
    /// <remarks>
    /// 线程安全：可并发调用
    /// <para>
    /// 保存使用 <see cref="Serializer"/> 序列化，文件扩展名同样由该序列化器决定；
    /// 目标目录不存在时不会自动创建，直接返回 false 并记录 Warning
    /// </para>
    /// <para>
    /// 保存成功后会把 <paramref name="config"/> 同步写入缓存：
    /// 该 Id 此前未加载过则新增缓存项，已加载过则覆盖原有对象；
    /// 同时更新该文件在 <see cref="Sha256"/> 中的哈希记录
    /// </para>
    /// <para>
    /// 并发保存同一项时写入与缓存更新由锁串行化，最终文件内容对应最后完成的写入；
    /// 该操作是阻塞的磁盘 IO，避免在高频路径中调用
    /// </para>
    /// <para>
    /// 保存会覆盖磁盘上的同名文件，属于不可逆操作，调用方应自行确认写入内容
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="classType"/> 或 <paramref name="config"/> 为 null
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="itemId"/> 为 null、空白或包含路径分隔符 / 非法文件名字符
    /// </exception>
    bool Save(Type classType, string itemId, object config, bool isRoot = false);

    /// <summary>
    /// 泛型版本的 <see cref="Save(Type, string, object, bool)"/>
    /// </summary>
    /// <typeparam name="TClass">配置分组类型</typeparam>
    /// <typeparam name="TConfig">配置类型</typeparam>
    /// <param name="itemId">配置项的 Id，决定写入的文件名</param>
    /// <param name="config">要保存的配置对象，不能为 null</param>
    /// <param name="isRoot">为 <see langword="true"/> 时写入 MOD 根目录，否则写入分组子目录</param>
    /// <returns>写入成功返回 <see langword="true"/>；分组未注册、序列化失败或 IO 失败返回 <see langword="false"/></returns>
    /// <remarks>
    /// 线程安全：可并发调用
    /// <para>
    /// 保存会覆盖磁盘上的同名文件，并同步更新缓存与 <see cref="Sha256"/> 记录，
    /// 调用前请确认内存内容即为期望写出的内容
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="config"/> 为 null</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="itemId"/> 为 null、空白或包含路径分隔符 / 非法文件名字符
    /// </exception>
    bool Save<TClass, TConfig>(string itemId, TConfig config, bool isRoot = false);

    /// <summary>
    /// 保存指定配置分组下所有已加载的配置项
    /// </summary>
    /// <param name="classType">配置分组类型</param>
    /// <returns>成功写入的文件数量；分组未注册时返回 0</returns>
    /// <remarks>
    /// 线程安全：可并发调用
    /// <para>
    /// 遍历的是调用瞬间的已加载项快照，期间新增或卸载的项可能不被本次保存反映；
    /// 单个配置项保存失败只记录 Warning 并跳过，不影响其余项的写入
    /// </para>
    /// <para>
    /// 仅保存缓存中已有的配置项，不会扫描目录，也不会删除磁盘上多余的旧文件
    /// </para>
    /// <para>
    /// 保存会覆盖磁盘上的同名文件，属于不可逆操作
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="classType"/> 为 null</exception>
    int Save(Type classType);

    /// <summary>
    /// 泛型版本的 <see cref="Save(Type)"/>
    /// </summary>
    /// <typeparam name="TClass">配置分组类型</typeparam>
    /// <returns>成功写入的文件数量；分组未注册时返回 0</returns>
    /// <remarks>
    /// 线程安全：可并发调用
    /// <para>
    /// 仅保存缓存中已有的配置项，保存会覆盖磁盘上的同名文件
    /// </para>
    /// </remarks>
    int Save<TClass>();

    /// <summary>
    /// 保存所有已注册分组下的全部已加载配置项
    /// </summary>
    /// <returns>成功写入的文件数量；无已加载项时返回 0</returns>
    /// <remarks>
    /// 线程安全：可并发调用
    /// <para>
    /// 等价于对所有已注册分组依次调用 <see cref="Save(Type)"/>；
    /// 遍历分组时看到的是调用瞬间的快照，期间新增的分组可能不被本次保存
    /// </para>
    /// <para>
    /// 单个配置项保存失败只记录 Warning 并跳过，不影响其余项的写入
    /// </para>
    /// </remarks>
    /// <warning>
    /// <b>全量保存会覆盖磁盘上所有对应文件，请谨慎调用。</b>
    /// <list type="bullet">
    /// <item>
    /// 缓存中的内容将无条件写回磁盘，已加载文件在磁盘上的手工修改会被覆盖且无法恢复；
    /// 调用前请确认缓存内容即为期望的最终内容，必要时先备份 MOD 目录
    /// </item>
    /// <item>
    /// 该操作不会删除磁盘上未被加载的文件，磁盘与缓存之间可能出现“缓存中没有的旧文件仍然存在”的残留
    /// </item>
    /// <item>
    /// 保存期间其他写操作（单项加载、卸载）会等待同一把锁，
    /// 因此写出内容对应保存开始时的缓存状态，不会与其他写操作交错
    /// </item>
    /// <item>
    /// 该操作会按配置项数量执行磁盘写入，属于耗时的 IO 密集型操作，
    /// 请避免在每帧或高频路径中调用，建议在明确的“保存设置”等用户操作中触发
    /// </item>
    /// <item>
    /// 在只读目录或权限不足的环境中调用会整体失败，此时返回的写入数量可能为 0
    /// </item>
    /// </list>
    /// </warning>
    int Save();

    /// <summary>
    /// 卸载指定配置分组下的单个配置项
    /// </summary>
    /// <param name="classType">配置分组类型</param>
    /// <param name="itemId">配置项的 Id</param>
    /// <returns>卸载成功返回 <see langword="true"/>，该配置项未加载返回 <see langword="false"/></returns>
    /// <remarks>
    /// 线程安全：可并发调用，并发卸载同一项时只有一个线程成功，其余返回 false
    /// <para>
    /// 仅从缓存中移除配置对象，不删除磁盘文件；
    /// 若希望修改内容落盘，应在卸载前先调用保存方法
    /// </para>
    /// <para>
    /// 若该配置项对应的文件路径不再被其他已加载项引用，同时清理其在
    /// <see cref="Sha256"/> 中的哈希记录；根目录模式下不同分组可能共享
    /// 同一文件，此时哈希会保留至最后一个引用被卸载
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="classType"/> 为 null</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="itemId"/> 为 null、空白或包含路径分隔符 / 非法文件名字符
    /// </exception>
    bool Unload(Type classType, string itemId);

    /// <summary>
    /// 泛型版本的 <see cref="Unload(Type, string)"/>
    /// </summary>
    /// <typeparam name="TClass">配置分组类型</typeparam>
    /// <param name="itemId">配置项的 Id</param>
    /// <returns>卸载成功返回 <see langword="true"/>，该配置项未加载返回 <see langword="false"/></returns>
    /// <remarks>
    /// 线程安全：可并发调用
    /// <para>
    /// 仅从缓存中移除配置对象，不删除磁盘文件
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentException">
    /// <paramref name="itemId"/> 为 null、空白或包含路径分隔符 / 非法文件名字符
    /// </exception>
    bool Unload<TClass>(string itemId);

    /// <summary>
    /// 卸载指定配置分组的全部配置项
    /// </summary>
    /// <param name="classType">配置分组类型</param>
    /// <returns>
    /// 成功卸载的配置项数量；分组未注册或该分组无已加载项时返回 0
    /// </returns>
    /// <remarks>
    /// 线程安全：可并发调用
    /// <para>
    /// 分组注册本身保留，后续可再次调用 <see cref="Load()"/> 或
    /// <see cref="Load(Type, Type, string, bool)"/> 重新填充
    /// </para>
    /// <para>
    /// 所有被卸载配置项对应的哈希记录在不再被其他分组引用时一并清理；
    /// 卸载仅影响缓存，不删除磁盘文件
    /// </para>
    /// <para>
    /// 返回值为 0 时无法区分“分组未注册”与“分组已注册但无已加载项”，
    /// 如需区分可先通过 <see cref="GetAllConfigType"/> 判断注册状态
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="classType"/> 为 null</exception>
    int Unload(Type classType);

    /// <summary>
    /// 泛型版本的 <see cref="Unload(Type)"/>
    /// </summary>
    /// <typeparam name="TClass">配置分组类型</typeparam>
    /// <returns>
    /// 成功卸载的配置项数量；分组未注册或该分组无已加载项时返回 0
    /// </returns>
    /// <remarks>
    /// 线程安全：可并发调用
    /// <para>
    /// 分组注册本身保留，后续可再次加载
    /// </para>
    /// </remarks>
    int Unload<TClass>();

    /// <summary>
    /// 卸载所有配置分组的全部配置项
    /// </summary>
    /// <returns>成功卸载的配置项总数；无已加载项时返回 0</returns>
    /// <remarks>
    /// 线程安全：可并发调用
    /// <para>
    /// 所有分组注册保留，<see cref="GetAllConfigType"/> 结果不变；
    /// 所有已加载配置项与哈希记录被清空
    /// </para>
    /// <para>
    /// 卸载仅影响缓存，不删除磁盘文件；如有未保存的修改，请在此前先调用保存方法
    /// </para>
    /// </remarks>
    int Unload();
}
