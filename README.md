# YongAnGame.ModuleLib

面向游戏 MOD 系统的通用模块库，提供配置加载、序列化、仓储管理等基础设施

[项目文档](https://yongangame.github.io/YongAnGame.ModuleLib/)

## 特性

- JSON / YAML 配置读写，统一使用 `IConfigSerializer`
- 按文件扩展名选择序列化器的 `IConfigSerializerFactory`
- 配置仓储 `IConfigRepository`：扫描目录、缓存配置、计算 SHA-256
- 标识符 `Id`：解析和比较 `ModId.ItemId:SubId`
- 仓储只依赖 `Microsoft.Extensions.Logging.ILogger`，不绑定具体日志实现
- 通过 Polyfill 兼容 `netstandard2.0` 等旧目标框架

## 项目结构

```

YongAnGame.ModuleLib/
├── Compatibility/          # 低框架静态扩展
├── Components/             # 通用值类型（Id 等）
├── Exceptions/             # 统一异常类型
├── Extensions/             # 扩展方法（工厂便捷入口等）
├── Features/
│   ├── Serializers/        # 序列化器实现（JSON、YAML）与工厂
│   ├── ConfigRepository    # 配置仓储默认实现
│   └── ConfigOptions       # 配置选项默认实现
└── Interfaces/
    ├── Configs/            # 配置相关接口
    ├── Repositories/       # 仓储相关接口
    └── IHasId.cs           # 带 Id 的数据对象契约

```

## 核心概念

### 序列化器（`IConfigSerializer`）

读写配置的统一入口，JSON 和 YAML 实现都实现该接口

```csharp
IReadOnlyList<string> Extensions { get; }
void AddTypeConverter(object converter);
T? Deserialize<T>(string text) where T : class;
object? Deserialize(string text, Type type);
string Serialize<T>(T value) where T : class;
T? DeserializeFromFile<T>(string filePath) where T : class;
void SerializeToFile<T>(T value, string filePath) where T : class;
```

约定：

- 读写可以并发调用，`AddTypeConverter` 由内部锁保护
- 格式错误与文件 IO 失败包装为 `SerializationException`
- 从文件加载失败时，错误消息中带上文件路径；YAML 语法错误还带有行列号
- 新增转换器后，后续调用立即生效

### 序列化器工厂（`IConfigSerializerFactory`）

按文件扩展名选择序列化器

```csharp
IConfigSerializerFactory factory = new ConfigSerializerFactory()
    .WithYaml();

var serializer = factory.ForFile("config.yaml");     // → YamlConfigSerializer
var jsonSerializer = factory.ForFile("config.json"); // → 默认 JSON
```

工厂构造时默认注册一个 JSON 序列化器；扩展名没有匹配到其他实现时使用它。

### 配置仓储（`IConfigRepository`）

从 MOD 目录加载配置，按分组类型缓存

```csharp
IConfigRepository repo = new ConfigRepository(logger, options, serializer, "example_mod");

// 分组类型必须是接口：目录名 = 接口名去掉首字母 I
repo.Add(typeof(ICharacterConfig), (typeof(CharacterData), false));
repo.Load();

if (repo.TryGetValue<ICharacterConfig, CharacterData>("char_001", out var data))
{
    // 使用 data
}
```

内部用 `ConcurrentDictionary` 保存缓存，查询不加锁；`Add`、`Load`、`Save`、`Unload` 由同一把锁串行执行。`itemId` 是文件名去掉扩展名，不能包含路径分隔符，也不能是 `.` 或 `..`。

### 标准仓储（`IStandardRepository<TKey, TData>`）

按类型键访问的仓储接口，只读部分拆在 `IReadOnlyStandardRepository<TKey, TData>` 中。

```csharp
public interface IReadOnlyStandardRepository<TKey, TData> : IEnumerable<TData>
    where TData : IHasId
{
    TData? GetValue(TKey key);
    bool TryGetValue(TKey key, [NotNullWhen(true)] out TData? data);
    bool ContainsKey(TKey key);
}

public interface IStandardRepository<TKey, TData>
    : IReadOnlyStandardRepository<TKey, TData>
    where TData : IHasId
{
    void Add(TData data);
    bool TryAdd(TData data);
}
```

遍历结果来自调用时的集合快照，并发修改时不会抛异常。

### 标识符（`Id`）

形如 `ModId.ItemId:SubId` 的结构化标识符，用于跨 MOD 引用。

```csharp
var id = new Id("example_mod", "char_001", subId: 0);
id.SameMod(other);           // 是否同一 MOD
id.SameItem(other);          // 是否同一项目（忽略 MOD）
id.SameModAndItem(other);    // 同一 MOD 下的同一项目
id.SameItemAndSubId(other);  // 跨 MOD 的同一项目同一序号
id.SameAll(other);           // 完全相等
```

- `SubId` 省略时按 0 处理，`a.b` 与 `a.b:0` 表示同一个 Id
- `net8.0` 及以上目标实现了 `IParsable<Id>`，可在泛型约束中统一处理
- 字段只读，可跨线程读取，也可作为字典键

## 多目标框架兼容

项目同时支持新老框架，缺失的 API 由这三类代码补齐：

| 工具 | 作用 | 提供的内容 |
|------|------|----------|
| **Polyfill**（SimonCropp） | BCL API 补齐 | `KeyValuePair.Deconstruct`、`HashData` 等 |
| **Microsoft.Bcl.HashCode** | 官方兼容包 | `HashCode.Combine` 等 |
| 本项目 **Compatibility** 文件 | 项目自维护 | `ThrowIfXxx` 静态扩展、`CallerArgumentExpression`（如未由 Polyfill 提供） |

调用点不需要写条件编译，下面这段代码在所有目标框架下都能编译：

```csharp
ArgumentException.ThrowIfNullOrWhiteSpace(modId);
ArgumentOutOfRangeException.ThrowIfNegative(subId);
```

低版本调用 `Compatibility` 中的静态扩展，高版本调用 BCL 自带方法。

## 环境要求

- **目标框架**：`netstandard2.0` / `net48` / `net8.0` / `net10.0` / `net11.0`
- **构建 SDK**：`.NET 10 SDK` 或更高（源码使用 C# 14 扩展成员；测试项目含 `net11.0` 目标，构建/测试解决方案需 .NET 11 SDK）
- **`System.Threading.Lock`**：仅在 `net10.0` 及以上目标启用，低版本自动回退到 `object`
- **推荐 IDE**：Visual Studio 2026

## 依赖

| 依赖 | 用途 |
|------|------|
| `System.Text.Json` | JSON 序列化 |
| `YamlDotNet` | YAML 序列化 |
| `Microsoft.Extensions.Logging.Abstractions` | 日志 |
| `Polyfill` | 低框架 BCL API Polyfill |
| `Microsoft.Bcl.HashCode` | `HashCode` 兼容 |
| `System.Memory` | 数组切片与 `Span` 支持 |
| `MinVer` | 版本管理 |
| `Microsoft.SourceLink.GitHub` | 跳转到 `GitHub` |

## 线程安全

- 序列化器（`JsonConfigSerializer` / `YamlConfigSerializer`）：`Serialize` / `Deserialize` 读取 volatile 字段，不加锁；`AddTypeConverter` 在锁内构建新配置后再替换引用，已经开始的调用继续使用旧配置
- 配置仓储（`ConfigRepository`）：查询使用 `ConcurrentDictionary`，不加锁；`Add` / `Load` / `Save` / `Unload` 由同一把锁串行执行
- `Id`：字段只读，可同时读取

`ConcurrentDictionary` 的遍历结果是弱一致快照，可能包含部分修改，但不会抛异常。需要严格一致的快照时，由调用方自行加锁。更细的说明见各接口的 XML 注释。
