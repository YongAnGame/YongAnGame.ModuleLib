using System.Text.Json;
using System.Text.Json.Serialization;
using YongAnGame.ModuleLib.Exceptions;
using YongAnGame.ModuleLib.Features.Serializers;

namespace YongAnGame.ModuleLib.Tests.Features.Serializers;

[TestClass]
public class JsonConfigSerializerTests
{
    private sealed class Sample
    {
        public string Name { get; init; } = "";
        public int Value { get; init; }
    }

    [TestMethod]
    public void RoundTrip_PreservesValues()
    {
        JsonConfigSerializer serializer = new();
        var original = new Sample { Name = "test", Value = 42 };

        string json = serializer.Serialize(original);
        Sample? deserialized = serializer.Deserialize<Sample>(json);

        Assert.IsNotNull(deserialized);
        Assert.AreEqual(original.Name, deserialized.Name);
        Assert.AreEqual(original.Value, deserialized.Value);
    }

    [TestMethod]
    public void Deserialize_EmptyString_ReturnsNull()
    {
        JsonConfigSerializer serializer = new();

        Sample? result = serializer.Deserialize<Sample>("");

        Assert.IsNull(result);
    }

    [TestMethod]
    public void Deserialize_Whitespace_ReturnsNull()
    {
        JsonConfigSerializer serializer = new();

        Sample? result = serializer.Deserialize<Sample>("   ");

        Assert.IsNull(result);
    }

    [TestMethod]
    public void Deserialize_InvalidJson_ThrowsSerializationException()
    {
        JsonConfigSerializer serializer = new();

        Assert.ThrowsExactly<SerializationException>(
            () => serializer.Deserialize<Sample>("{ invalid json"));
    }

    [TestMethod]
    public void Serialize_Null_ThrowsArgumentNullException()
    {
        JsonConfigSerializer serializer = new();

        Assert.ThrowsExactly<ArgumentNullException>(
            () => serializer.Serialize<Sample>(null!));
    }

    [TestMethod]
    public void Deserialize_Generic_ReturnsObject()
    {
        JsonConfigSerializer serializer = new();
        string json = """{"name":"test","value":42}""";

        object? result = serializer.Deserialize<Sample>(json);

        Assert.IsNotNull(result);
        var sample = result as Sample;
        Assert.IsNotNull(sample);
        Assert.AreEqual("test", sample.Name);
    }

    [TestMethod]
    public void Deserialize_RuntimeType_ReturnsObject()
    {
        JsonConfigSerializer serializer = new();
        string json = """{"name":"test","value":42}""";

        object? result = serializer.Deserialize(json, typeof(Sample));

        var sample = result as Sample;
        Assert.IsNotNull(sample);
        Assert.AreEqual("test", sample.Name);
        Assert.AreEqual(42, sample.Value);
    }

    [TestMethod]
    public void Deserialize_RuntimeType_NullType_ThrowsArgumentNullException()
    {
        JsonConfigSerializer serializer = new();

        Assert.ThrowsExactly<ArgumentNullException>(
            () => serializer.Deserialize("{}", null!));
    }

    [TestMethod]
    public void Deserialize_RuntimeType_Whitespace_ReturnsNull()
    {
        JsonConfigSerializer serializer = new();

        object? result = serializer.Deserialize("   ", typeof(Sample));

        Assert.IsNull(result);
    }

    [TestMethod]
    public void Deserialize_RuntimeType_InvalidJson_ThrowsSerializationException()
    {
        JsonConfigSerializer serializer = new();

        Assert.ThrowsExactly<SerializationException>(
            () => serializer.Deserialize("{ invalid json", typeof(Sample)));
    }

    [TestMethod]
    public void Serialize_CircularReference_ThrowsSerializationException()
    {
        JsonConfigSerializer serializer = new();
        CycleNode node = new();
        node.Next = node;

        Assert.ThrowsExactly<SerializationException>(
            () => serializer.Serialize(node));
    }

    // ──────────────────────────────────────────────
    // 文件
    // ──────────────────────────────────────────────

    [TestMethod]
    public void DeserializeFromFile_Missing_ThrowsFileNotFound()
    {
        JsonConfigSerializer serializer = new();

        Assert.ThrowsExactly<FileNotFoundException>(
            () => serializer.DeserializeFromFile<Sample>("nonexistent.json"));
    }

    [TestMethod]
    public void SerializeToFile_CreatesDirectory()
    {
        JsonConfigSerializer serializer = new();
        string tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        string filePath = Path.Combine(tempDir, "sub", "config.json");

        try
        {
            serializer.SerializeToFile(new Sample { Name = "x" }, filePath);

            Assert.IsTrue(File.Exists(filePath));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [TestMethod]
    public void DeserializeFromFile_InvalidContent_IncludesFilePath()
    {
        JsonConfigSerializer serializer = new();
        string tempDir = Path.Combine(Path.GetTempPath(), "ModuleLibTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string filePath = Path.Combine(tempDir, "bad.json");
        File.WriteAllText(filePath, "{ invalid");

        try
        {
            SerializationException exception = Assert.ThrowsExactly<SerializationException>(
                () => serializer.DeserializeFromFile<Sample>(filePath));

            Assert.IsTrue(exception.Message.IndexOf(filePath, StringComparison.Ordinal) >= 0);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [TestMethod]
    public void DeserializeFromFile_ReadFailed_ThrowsSerializationException()
    {
        JsonConfigSerializer serializer = new();
        string tempDir = Path.Combine(Path.GetTempPath(), "ModuleLibTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string filePath = Path.Combine(tempDir, "locked.json");
        File.WriteAllText(filePath, """{"name":"test"}""");

        try
        {
            using (FileStream lockStream = new(
                filePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.ThrowsExactly<SerializationException>(
                    () => serializer.DeserializeFromFile<Sample>(filePath));
            }
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [TestMethod]
    public void SerializeToFile_WriteFailed_ThrowsSerializationException()
    {
        JsonConfigSerializer serializer = new();
        string tempDir = Path.Combine(Path.GetTempPath(), "ModuleLibTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string blocker = Path.Combine(tempDir, "blocker");
        File.WriteAllText(blocker, "");
        string filePath = Path.Combine(blocker, "config.json");

        try
        {
            Assert.ThrowsExactly<SerializationException>(
                () => serializer.SerializeToFile(new Sample { Name = "test" }, filePath));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    // ──────────────────────────────────────────────
    // 并发
    // ──────────────────────────────────────────────

    [TestMethod]
    public void Deserialize_Concurrent_DoesNotThrow()
    {
        JsonConfigSerializer serializer = new();
        string json = """{"name":"test","value":42}""";

        Parallel.For(0, 1000, _ =>
        {
            Sample? result = serializer.Deserialize<Sample>(json);
            Assert.IsNotNull(result);
        });
    }

    [TestMethod]
    public void AddTypeConverter_ThenDeserialize_AppliesConverter()
    {
        var serializer = new JsonConfigSerializer();
        serializer.AddTypeConverter(new UpperCaseStringConverter());

        WithString? result = serializer.Deserialize<WithString>("""{"text":"hello"}""");

        Assert.AreEqual("HELLO", result!.Text);
    }

    [TestMethod]
    [DataRow(null, DisplayName = "null")]
    [DataRow("not a converter", DisplayName = "类型不匹配")]
    public void AddTypeConverter_InvalidType_ThrowsSerializationException(object? converter)
    {
        JsonConfigSerializer serializer = new();

        Assert.ThrowsExactly<SerializationException>(
            () => serializer.AddTypeConverter(converter!));
    }

    private sealed class CycleNode
    {
        public CycleNode? Next { get; set; }
    }

    private sealed class WithString
    {
        public string Text { get; set; } = "";
    }

    private sealed class UpperCaseStringConverter
        : JsonConverter<string>
    {
        public override string Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options)
            => reader.GetString()!.ToUpperInvariant();

        public override void Write(
            Utf8JsonWriter writer,
            string value,
            JsonSerializerOptions options)
            => writer.WriteStringValue(value);
    }
}
