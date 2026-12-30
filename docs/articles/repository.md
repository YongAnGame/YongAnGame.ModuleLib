# 配置仓储

`IConfigRepository` 从 MOD 目录加载配置，按分组类型缓存，维护文件哈希，也可以按需卸载。

## 核心概念

- 分组：按配置类型分组。分组类型必须是接口，例如 `ICharacterConfig` 对应 `Character/` 目录
- 项：分组内的单个配置文件，用 `itemId` 标识。`itemId` 是文件名去掉扩展名，不能包含 `/`、`\`、`:` 等路径分隔符，也不能是 `.` 或 `..`；`modId` 同理
- 键：`(分组类型, itemId)` 唯一确定一份配置

### 分组类型必须是接口

仓储用 `classType.Name[1..]` 推导子目录名，也就是直接截掉类型名的第一个字符。例如：

| 分组接口 | 目录名 |
|---------|--------|
| `ICharacterConfig` | `Character` |
| `IWeaponConfig` | `Weapon` |
| `IGlobalConfig` | `Global` |

仓储不会检查传入的类型是不是接口。传具体类（比如 `CharacterConfig`）时目录名会变成 `haracterConfig`，结果就是加载不到配置，也不会报错。

## 注册与加载

```csharp
// 注册分组，分组类型必须是接口
repo.Add(typeof(ICharacterConfig), (typeof(CharacterData), isRoot: false));

// 扫描所有已注册分组并加载
repo.Load();
```

`Add` 只登记分组和读取方式，不会扫描目录；`Load` 才读取文件。

## 目录约定

```
Mods/
└── {modId}/
    ├── Character/              # 分组目录 = 接口名去掉首字母 I
    │   ├── chestnut.json
    │   └── chestnut.yaml
    └── Weapon/
        └── 83079.json
```

`isRoot: true` 时从 `Mods/{modId}/` 根目录查找，不进入子目录。

## 序列化器限制

`ConfigRepository` 的构造函数只接收一个 `IConfigSerializer`，仓储只处理该序列化器声明的扩展名。如果 MOD 同时有 `.json` 和 `.yaml` 配置：

- 为每种格式各创建一个仓储实例，各自 `Add` 对应的分组
- 未匹配 `Serializer.Extensions` 的文件会被静默跳过

`IConfigSerializerFactory` 只是给调用方按扩展名选择序列化器的，仓储不会主动用它。

## 查询

```csharp
// 单个查询
var data = repo.GetValue<ICharacterConfig, CharacterData>("chestnut");

// 尝试查询
if (repo.TryGetValue<ICharacterConfig, CharacterData>("chestnut", out var data))
{
    // 使用 data
}

// 遍历某分组所有项
foreach (Id id in repo.GetAllId<ICharacterConfig>())
{
    Console.WriteLine(id.ItemId);
}

// 所有分组类型
foreach (Type t in repo.GetAllConfigType())
{
    Console.WriteLine(t.Name);
}
```

## 卸载

用于热重载、Mod 卸载、资源释放等场景。卸载只清理内存缓存，不删除磁盘文件。

```csharp
// 卸载单个项
repo.Unload<ICharacterConfig>("chestnut");

// 卸载整个分组的全部项，分组注册保留
repo.Unload(typeof(ICharacterConfig));

// 卸载所有分组的全部项，所有分组注册保留
repo.Unload();
```

`Unload` 系列方法的返回值：

| 方法 | 返回值 | 说明 |
|------|--------|------|
| `Unload(Type, string)` | 该项存在并卸载成功返回 `true`，否则 `false` | 移除单个配置项 |
| `Unload<T>(string)` | 同上 | 泛型版本 |
| `Unload(Type)` | 成功卸载的配置项数量；分组未注册或已无项时返回 `0` | 移除该分组全部项 |
| `Unload<T>()` | 同上 | 泛型版本 |
| `Unload()` | 成功卸载的配置项总数 | 移除所有分组的全部项 |

卸载某一项时，如果对应的文件路径已经不再被其他分组引用，它的哈希也会从 `Sha256` 中移除。`isRoot: true` 时不同分组可能共用同一个文件，这种情况下哈希会保留到最后一个引用被卸载。

`Unload(Type)` 和 `Unload()` 只清空配置项，分组注册仍然保留，之后可以再次调用 `Load()` 或 `Load<TClass, TConfig>`。

## 热重载

单项重载就是先卸载再加载：

```csharp
repo.Unload<ICharacterConfig>("chestnut");
repo.Load<ICharacterConfig, CharacterData>("chestnut");
```

## 哈希

`Sha256` 属性返回所有已加载配置文件的整体哈希：

```csharp
string hash = repo.Sha256;
```

实现上先对所有文件的 SHA-256 排序，再拼接计算哈希，所以结果与文件加载顺序无关。

用途：

- 热重载时判断配置是否有变化
- 存档时记录配置版本
- 客户端 / 服务器一致性校验

加载或卸载进行中读取 `Sha256`，得到的是读取那一刻已加载文件的哈希集合，不保证对应某个完整时刻。尽量在 `Load()` / `Unload` 系列调用完成后再读。

## 线程安全

- 内部用四个 `ConcurrentDictionary` 保存状态：分组→表、表内 `itemId`→对象、`itemId`→路径、分组→注册信息
- 查询不加锁；`Add`、单项 `Load`、`Save`、`Unload` 由同一把锁串行执行
- `Load()` 全量扫描不持锁，每加载一项时单独加锁
- 多个线程同时加载同一项时，只有一个线程返回 `true`，其余返回 `false`
- 多个线程同时卸载同一项时，只有一个线程能移除成功
- `GetAllId` / `GetAllConfigType` 返回调用时的 `Keys` 集合；`Load()` 遍历分组期间新增的分组可能不在本次扫描范围内

加载操作在读取文件前先取到当前分组表，写回缓存前会在锁内检查这张表是否已被 `Unload` 替换。如果已被替换，本次加载返回 `false`，不会写进旧表。查询方在卸载完成前仍可能读到旧表。

## 生命周期

典型用法：

```
启动阶段（可并发）
├─ Add 注册所有分组
└─ Load 扫描并加载

运行阶段（只读）
├─ GetValue / TryGetValue
└─ GetAllId / GetAllConfigType

卸载阶段
├─ Unload<T>(itemId)         单项卸载
├─ Unload<T>()               整组卸载
└─ Unload()                  全部卸载
```
