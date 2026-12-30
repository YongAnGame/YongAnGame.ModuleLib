# 线程安全模型

本库的公开接口允许并发调用，但不同实现的做法不一样。下面按类型分别说明。

## 三类实现

| 类型 | 线程模型 |
|------|----------|
| `IConfigSerializer`（JSON / YAML） | 不可变快照替换 |
| `IConfigRepository`（`ConfigRepository`） | 并发字典 + 写操作串行化 |
| `Id` | 不可变值类型 |

## 一、不可变快照替换（序列化器）

适用于 `IConfigSerializer` 的 `AddTypeConverter`。

| 路径 | 策略 |
|------|------|
| 读 | 无锁，`volatile` 字段直接读 |
| 写 | 加锁，构建新状态后原子替换 |

读线程拿到的是某个时刻的完整快照，不会看到构建到一半的状态。

```csharp
private volatile IReadOnlyDictionary<Type, object> _converters;
private readonly Lock _writeLock = new();

public void AddTypeConverter(object converter)
{
    lock (_writeLock)
    {
        // 1. 基于旧状态构建新状态
        var next = new Dictionary<Type, object>(_converters)
        {
            [converter.GetType()] = converter
        };

        // 2. 原子替换
        _converters = next;
    }
}

public object? Find(Type type)
{
    // 一次读取到本地，后续遍历基于同一快照
    var snapshot = _converters;
    return snapshot.TryGetValue(type, out var converter) ? converter : null;
}
```

枚举语义：`foreach` 遍历快照集合时，看到的是进入循环那一刻的完整内容，不因并发修改抛异常。

## 二、并发字典（配置仓储）

`ConfigRepository` 使用四个 `ConcurrentDictionary`：

- 分组类型 → (itemId → 配置对象)
- 分组类型 → (itemId → 文件路径)
- 文件路径 → 文件哈希
- 分组类型 → (配置类型, isRoot) 注册信息

| 路径 | 策略 |
|------|------|
| 读 | 无锁 |
| 写 | 同一把 `object` 锁（Monitor）串行化 `Add` / `Load` / `Save` / `Unload` |

并发加载同一项时只有一个线程成功（由 `TryAdd` 的返回值判断）；并发卸载同一项时也只有一个线程能移除成功（`TryRemove`）。

枚举语义：`ConcurrentDictionary` 的枚举是弱一致快照，遍历期间其他线程增删元素不会抛异常，但结果可能包含一部分修改。`GetAllId` / `GetAllConfigType` 返回的是属性访问时的 `Keys` 集合。

加载与卸载交错时，单个 `Load` 会在读取文件前取到分组表，写回缓存前再在锁内确认这张表没有被 `Unload` 替换。如果表已经被替换，本次加载返回 `false`，不会写进旧表，所以不会出现加载返回 `true` 但查不到配置的情况。查询方在卸载完成前仍可能读到旧表。

## 三、不可变值类型（`Id`）

`Id` 是 `struct`，字段在构造后不再变化，可以跨线程读取，也可以作为字典键。

## 并发场景

### 场景 1：并发读（最常见）

多个线程同时调用 `Deserialize` / `TryGetValue` 时，读路径不加锁。

### 场景 2：读 + 写混合

一个线程 `AddTypeConverter` / `Load` / `Unload`，其他线程读取：

- 读取线程在当前这次调用中使用的仍是旧状态
- 新增的转换器或配置项从下一次读取开始生效
- 不会读到构建到一半的对象

### 场景 3：并发写

多个线程同时 `AddTypeConverter`：

- `Lock` 保证“构建 + 替换”互斥
- 每次替换生成新快照，最终状态包含所有添加的转换器
- 顺序不定，但结果正确

多个线程同时 `Add` / `Load` / `Save` / `Unload`：

- 写操作由同一把锁串行化，不会交错修改缓存
- 同一项并发加载只有一个成功，其余返回 `false`
- 加载与卸载竞争时，加载要么完整写入、要么返回 `false`，不会丢失更新

## 不保证的部分

| 项 | 说明 |
|----|------|
| 跨项一致性 | `Sha256` 在并发加载或卸载期间不保证对应某一完整时刻 |
| 枚举完整性 | `Load()` 遍历分组时不持锁；遍历期间新增的分组可能不被本次扫描，单个项的写入仍在锁内完成 |
| 文件写入 | `SerializeToFile` 并发写同一路径内容取决于顺序 |
| 并发卸载共享路径 | 写操作已串行化，哈希清理在锁内完成；读取方仍可能短暂看到旧表 |

以上行为在相关接口的 XML 注释里也有说明。

## 与业务线程安全的分工

本库处理的是内部状态在并发下的安全：

- 并发调用不会导致内部集合损坏或抛异常
- 不会读到构造到一半的对象
- 已加锁的写操作不会互相覆盖缓存

磁盘文件层面的并发写入（比如两个线程同时写同一个文件）不在这个范围内，需要调用方自己协调。

## `Lock` 类型

在 `net10.0` 及以上目标使用 `System.Threading.Lock`；低版本回退到 `object`：

```csharp
#if NET10_0_OR_GREATER
    private readonly Lock _writeLock = new();
#else
    private readonly object _writeLock = new();
#endif
```

调用方不需要根据目标框架写不同的代码。
