using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.Serialization;
using YongAnGame.ModuleLib.Exceptions;
using YongAnGame.ModuleLib.Features.Serializers;

namespace YongAnGame.ModuleLib.Tests.Features.Serializers;

[TestClass]
public class YamlConfigSerializerTests
{
    private sealed class Sample
    {
        public string Name { get; init; } = "";
        public int Value { get; init; }
    }

    [TestMethod]
    public void RoundTrip_PreservesValues()
    {
        YamlConfigSerializer serializer = new();
        var original = new Sample { Name = "test", Value = 42 };

        string yaml = serializer.Serialize(original);
        Sample? deserialized = serializer.Deserialize<Sample>(yaml);

        Assert.IsNotNull(deserialized);
        Assert.AreEqual(original.Name, deserialized.Name);
        Assert.AreEqual(original.Value, deserialized.Value);
    }

    [TestMethod]
    public void Deserialize_EmptyString_ReturnsNull()
    {
        YamlConfigSerializer serializer = new();

        Sample? result = serializer.Deserialize<Sample>("");

        Assert.IsNull(result);
    }

    [TestMethod]
    public void Deserialize_RuntimeType_ReturnsObject()
    {
        YamlConfigSerializer serializer = new();

        object? result = serializer.Deserialize("name: test\nvalue: 42", typeof(Sample));

        var sample = result as Sample;
        Assert.IsNotNull(sample);
        Assert.AreEqual("test", sample.Name);
        Assert.AreEqual(42, sample.Value);
    }

    [TestMethod]
    public void Deserialize_RuntimeType_NullType_ThrowsArgumentNullException()
    {
        YamlConfigSerializer serializer = new();

        Assert.ThrowsExactly<ArgumentNullException>(
            () => serializer.Deserialize("name: test", null!));
    }

    [TestMethod]
    public void Deserialize_RuntimeType_Whitespace_ReturnsNull()
    {
        YamlConfigSerializer serializer = new();

        object? result = serializer.Deserialize("   ", typeof(Sample));

        Assert.IsNull(result);
    }

    [TestMethod]
    public void Deserialize_RuntimeType_InvalidYaml_ThrowsSerializationException()
    {
        YamlConfigSerializer serializer = new();

        Assert.ThrowsExactly<SerializationException>(
            () => serializer.Deserialize("{ invalid: yaml: :", typeof(Sample)));
    }

    [TestMethod]
    public void Serialize_Null_ThrowsArgumentNullException()
    {
        YamlConfigSerializer serializer = new();

        Assert.ThrowsExactly<ArgumentNullException>(
            () => serializer.Serialize<Sample>(null!));
    }

    [TestMethod]
    public void Deserialize_InvalidYaml_ThrowsSerializationException()
    {
        YamlConfigSerializer serializer = new();

        Assert.ThrowsExactly<SerializationException>(
            () => serializer.Deserialize<Sample>("{ invalid: yaml: :"));
    }

    [TestMethod]
    public void AddTypeConverter_WrongType_ThrowsSerializationException()
    {
        var serializer = new YamlConfigSerializer();

        Assert.ThrowsExactly<SerializationException>(
            () => serializer.AddTypeConverter(new object()));
    }

    [TestMethod]
    public void AddTypeConverter_ThenRoundTrip_AppliesConverter()
    {
        YamlConfigSerializer serializer = new();
        serializer.AddTypeConverter(new PointConverter());
        var original = new WithPoint { Position = new Point { X = 3, Y = 4 } };

        string yaml = serializer.Serialize(original);
        WithPoint? result = serializer.Deserialize<WithPoint>(yaml);

        Assert.IsNotNull(result);
        Assert.AreEqual(3, result.Position.X);
        Assert.AreEqual(4, result.Position.Y);
    }

    [TestMethod]
    public void Deserialize_Concurrent_DoesNotThrow()
    {
        YamlConfigSerializer serializer = new();
        string yaml = "name: test\nvalue: 42";

        Parallel.For(0, 1000, _ =>
        {
            Sample? result = serializer.Deserialize<Sample>(yaml);
            Assert.IsNotNull(result);
        });
    }

    // ──────────────────────────────────────────────
    // 文件
    // ──────────────────────────────────────────────

    [TestMethod]
    public void DeserializeFromFile_Missing_ThrowsFileNotFound()
    {
        YamlConfigSerializer serializer = new();

        Assert.ThrowsExactly<FileNotFoundException>(
            () => serializer.DeserializeFromFile<Sample>("nonexistent.yaml"));
    }

    [TestMethod]
    public void DeserializeFromFile_ValidFile_ReturnsObject()
    {
        YamlConfigSerializer serializer = new();
        string tempDir = Path.Combine(Path.GetTempPath(), "ModuleLibTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string filePath = Path.Combine(tempDir, "config.yaml");
        File.WriteAllText(filePath, "name: test\nvalue: 42");

        try
        {
            Sample? result = serializer.DeserializeFromFile<Sample>(filePath);

            Assert.IsNotNull(result);
            Assert.AreEqual("test", result.Name);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [TestMethod]
    public void DeserializeFromFile_InvalidContent_IncludesFilePath()
    {
        YamlConfigSerializer serializer = new();
        string tempDir = Path.Combine(Path.GetTempPath(), "ModuleLibTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string filePath = Path.Combine(tempDir, "bad.yaml");
        File.WriteAllText(filePath, "{ invalid: yaml: :");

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
        YamlConfigSerializer serializer = new();
        string tempDir = Path.Combine(Path.GetTempPath(), "ModuleLibTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string filePath = Path.Combine(tempDir, "locked.yaml");
        File.WriteAllText(filePath, "name: test");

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
    public void SerializeToFile_CreatesDirectory()
    {
        YamlConfigSerializer serializer = new();
        string tempDir = Path.Combine(Path.GetTempPath(), "ModuleLibTests", Guid.NewGuid().ToString("N"));
        string filePath = Path.Combine(tempDir, "sub", "config.yaml");

        try
        {
            serializer.SerializeToFile(new Sample { Name = "x" }, filePath);

            Assert.IsTrue(File.Exists(filePath));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [TestMethod]
    public void SerializeToFile_WriteFailed_ThrowsSerializationException()
    {
        YamlConfigSerializer serializer = new();
        string tempDir = Path.Combine(Path.GetTempPath(), "ModuleLibTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string blocker = Path.Combine(tempDir, "blocker");
        File.WriteAllText(blocker, "");
        string filePath = Path.Combine(blocker, "config.yaml");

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

    private sealed class Point
    {
        public int X { get; init; }
        public int Y { get; init; }
    }

    private sealed class WithPoint
    {
        public Point Position { get; init; } = new();
    }

    private sealed class PointConverter : IYamlTypeConverter
    {
        public bool Accepts(Type type) => type == typeof(Point);

        public object? ReadYaml(IParser parser, Type type, ObjectDeserializer rootDeserializer)
        {
            string text = parser.Consume<Scalar>().Value;
            string[] parts = text.Split(',');
            return new Point { X = int.Parse(parts[0]), Y = int.Parse(parts[1]) };
        }

        public void WriteYaml(
            IEmitter emitter, object? value, Type type, ObjectSerializer serializer)
        {
            Point point = (Point)value!;
            emitter.Emit(new Scalar($"{point.X},{point.Y}"));
        }
    }
}
