# 序列化器

`IConfigSerializer` 是读写配置的统一入口，目前有 JSON 和 YAML 两个实现。

## 支持的格式

| 格式 | 实现类 | 扩展名 |
|------|--------|--------|
| JSON | `JsonConfigSerializer` | `.json` |
| YAML | `YamlConfigSerializer` | `.yaml`、`.yml` |

两者都实现 `IConfigSerializer`，调用方通过接口使用，不需要引用具体实现类型。

## 基本用法

```csharp
IConfigSerializer serializer = new JsonConfigSerializer();

// 序列化
string json = serializer.Serialize(myObject);

// 反序列化
var obj = serializer.Deserialize<MyConfig>(json);

// 从文件读
var config = serializer.DeserializeFromFile<MyConfig>("config.json");

// 写文件
serializer.SerializeToFile(myObject, "config.json");
```

## 运行时类型

当目标类型只在运行时确定时，使用非泛型重载：

```csharp
Type configType = typeof(MyConfig);
object? config = serializer.Deserialize(json, configType);
```

## 添加类型转换器

自定义类型通过转换器扩展：

### JSON

```csharp
public sealed class GridCellConverter : JsonConverter<GridCell>
{
    public override GridCell Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options)
    {
        var text = reader.GetString()!;
        var parts = text.Split(',');
        return new GridCell(int.Parse(parts[0]), int.Parse(parts[1]));
    }

    public override void Write(
        Utf8JsonWriter writer,
        GridCell value,
        JsonSerializerOptions options)
    {
        writer.WriteStringValue($"{value.X},{value.Y}");
    }
}

serializer.AddTypeConverter(new GridCellConverter());
```

### YAML

```csharp
public sealed class GridCellConverter : IYamlTypeConverter
{
    public bool Accepts(Type type) => type == typeof(GridCell);

    public object? ReadYaml(IParser parser, Type type, ObjectDeserializer rootDeserializer)
    {
        var text = parser.Consume<Scalar>().Value;
        var parts = text.Split(',');
        return new GridCell(int.Parse(parts[0]), int.Parse(parts[1]));
    }

    public void WriteYaml(IEmitter emitter, object? value, Type type, ObjectSerializer serializer)
    {
        var cell = (GridCell)value!;
        emitter.Emit(new Scalar($"{cell.X},{cell.Y}"));
    }
}

serializer.AddTypeConverter(new GridCellConverter());
```

## 多格式工厂

`IConfigSerializerFactory` 按文件扩展名选择合适的序列化器：

```csharp
IConfigSerializerFactory factory = new ConfigSerializerFactory()
    .WithYaml();

factory.ForFile("data.json");   // → JsonConfigSerializer
factory.ForFile("data.yaml");   // → YamlConfigSerializer
factory.ForFile("data.yml");    // → YamlConfigSerializer
```

工厂构造时默认注册 `JsonConfigSerializer` 作为兜底，扩展名不匹配任何实现时使用。

### 工厂与仓储的关系

`ConfigRepository` 的构造函数只接收一个 `IConfigSerializer`，不接收工厂：

- 工厂用于调用方按需获取序列化器实例
- 一个仓储实例只处理一个序列化器声明的扩展名
- 希望同一 MOD 支持多种格式时，为每种格式创建独立仓储实例

## 异常约定

序列化器把格式错误和文件 IO 失败包装为 `SerializationException`：

```csharp
try
{
    var config = serializer.DeserializeFromFile<MyConfig>("bad.json");
}
catch (SerializationException ex)
{
    // 统一处理：JSON/YAML 格式错误、文件不存在、读写失败
    logger.LogError(ex, "配置加载失败");
}
```

- `JsonException` / `YamlException` 会包装为 `SerializationException`，消息保留底层原因
- `DeserializeFromFile` 在文件不存在时抛 `FileNotFoundException`；读取失败时抛 `SerializationException`
- YAML 泛型重载的格式错误消息会附带行、列位置
- `NotSupportedException` 等类型/运行时异常按原样抛出，不会被包装

## 线程安全

- 读操作可以并发调用，路径不加锁
- `AddTypeConverter` 在锁内重建配置，再替换 volatile 引用
- 添加转换器后，后续调用使用新配置；已经在执行的调用继续使用旧配置
