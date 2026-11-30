# 线程安全模型

本库所有公开接口均承诺线程安全，但**不同实现的内部机制不同**。阅读本节时按具体类型区分。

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

读线程要么拿到旧快照、要么拿到新快照，**不会看到半成品**。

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

并发加载同一项时只有一个线程成功（`TryAdd` 的返回值区分）；并发卸载同一项时也只有一个线程成功（`TryRemove`）。

**枚举语义**：`ConcurrentDictionary` 的枚举是弱一致快照——遍历期间其他线程的增删**不会抛异常**，但可能反映部分修改。这不同于不可变快照，但满足“不会崩溃、不会读到半初始化状态”的承诺。`GetAllId` / `GetAllConfigType` 返回的是属性访问那一刻的 `Keys` 集合。

**加载与卸载的交错**：单个 `Load` 在读取文件前捕获分组表，写入缓存前会在同一把锁内确认该表仍未被 `Unload` 替换。若期间分组被卸载，本次加载返回 `false`，不会把配置写进已被丢弃的旧表，因此不会出现“加载返回成功、查询却查不到”的丢失更新。查询方仍可能读到卸载前的旧表，这是快照语义。

## 三、不可变值类型（`Id`）

`Id` 是 `struct`，所有字段在构造时确定，无法修改。天然线程安全，可作为字典键跨线程共享。

## 并发场景

### 场景 1：并发读（最常见）

多个线程同时 `Deserialize` / `TryGetValue`，**完全无锁**，性能无损失。

### 场景 2：读 + 写混合

一个线程 `AddTypeConverter` / `Load` / `Unload`，其他线程读取：

- 读取线程看到旧状态，功能正常
- 新增的转换器 / 配置项在下次读取时生效
- 不会出现半成品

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

这些都写在各接口的 XML 注释中，调用方需按语义使用。

## 与业务线程安全的分工

本库保证的是**内部状态安全**：

- 不会因为并发而崩溃
- 不会读到半成品
- 不会因竞争丢失更新

**业务语义**（如“并发写同一文件不互相覆盖”）需调用方自行加锁。

## `Lock` 类型

在 `net10.0` 及以上目标使用 `System.Threading.Lock`；低版本回退到 `object`：

```csharp
#if NET10_0_OR_GREATER
    private readonly Lock _writeLock = new();
#else
    private readonly object _writeLock = new();
#endif
```

行为对调用方透明。