using YongAnGame.ModuleLib.Components;

namespace YongAnGame.ModuleLib.Tests.Components;

[TestClass]
public class ResourceObjectTests
{
    [TestMethod]
    public void GetObjectType_ReturnsRuntimeType()
    {
        ResourceObject obj = new("text");

        Assert.AreEqual(typeof(string), obj.GetObjectType());
    }

    [TestMethod]
    public void GetObjectType_NullValue_ReturnsNull()
    {
        ResourceObject obj = new(null);

        Assert.IsNull(obj.GetObjectType());
    }

    [TestMethod]
    public void TryGetObject_CompatibleType_ReturnsTrueAndValue()
    {
        ResourceObject obj = new("text");

        bool result = obj.TryGetObject<string>(out string? value);

        Assert.IsTrue(result);
        Assert.AreEqual("text", value);
    }

    [TestMethod]
    public void TryGetObject_IncompatibleType_ReturnsFalseAndDefault()
    {
        ResourceObject obj = new(42);

        bool result = obj.TryGetObject<string>(out string? value);

        Assert.IsFalse(result);
        Assert.IsNull(value);
    }

    [TestMethod]
    public void TryGetObject_NullReferenceType_ReturnsTrueAndNull()
    {
        ResourceObject obj = new(null);

        bool result = obj.TryGetObject<string>(out string? value);

        Assert.IsTrue(result);
        Assert.IsNull(value);
    }

    [TestMethod]
    public void TryGetObject_NullNullableValueType_ReturnsTrueAndNull()
    {
        ResourceObject obj = new(null);

        bool result = obj.TryGetObject<int?>(out int? value);

        Assert.IsTrue(result);
        Assert.IsNull(value);
    }

    [TestMethod]
    public void TryGetObject_NullNonNullableValueType_ReturnsFalse()
    {
        ResourceObject obj = new(null);

        bool result = obj.TryGetObject<int>(out int value);

        Assert.IsFalse(result);
        Assert.AreEqual(0, value);
    }

    [TestMethod]
    public void GetObject_CompatibleType_ReturnsValue()
    {
        ResourceObject obj = new(42);

        int value = obj.GetObject<int>();

        Assert.AreEqual(42, value);
    }

    [TestMethod]
    public void GetObject_NullReferenceType_ReturnsNull()
    {
        ResourceObject obj = new(null);

        string? value = obj.GetObject<string>();

        Assert.IsNull(value);
    }

    [TestMethod]
    public void GetObject_NullNullableValueType_ReturnsNull()
    {
        ResourceObject obj = new(null);

        int? value = obj.GetObject<int?>();

        Assert.IsNull(value);
    }

    [TestMethod]
    public void GetObject_IncompatibleType_ThrowsInvalidCastException()
    {
        ResourceObject obj = new("text");

        Assert.ThrowsExactly<InvalidCastException>(() => obj.GetObject<int>());
    }

    [TestMethod]
    public void GetObject_NullValueType_ThrowsInvalidCastException()
    {
        ResourceObject obj = new(null);

        Assert.ThrowsExactly<InvalidCastException>(() => obj.GetObject<int>());
    }

    [TestMethod]
    public void Is_MatchesTryGetObject()
    {
        ResourceObject text = new("text");
        ResourceObject number = new(42);
        ResourceObject empty = new(null);

        Assert.IsTrue(text.Is<string>());
        Assert.IsFalse(text.Is<int>());
        Assert.IsTrue(number.Is<int>());
        Assert.IsTrue(empty.Is<string>());
        Assert.IsTrue(empty.Is<int?>());
        Assert.IsFalse(empty.Is<int>());
    }

    [TestMethod]
    public void ToString_Object_ReturnsObjectString()
    {
        ResourceObject obj = new(42);

        Assert.AreEqual("42", obj.ToString());
    }

    [TestMethod]
    public void ToString_Null_ReturnsEmptyString()
    {
        ResourceObject obj = new(null);

        Assert.AreEqual(string.Empty, obj.ToString());
    }
}
