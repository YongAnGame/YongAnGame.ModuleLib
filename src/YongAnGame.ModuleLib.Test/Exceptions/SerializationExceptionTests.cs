using YongAnGame.ModuleLib.Exceptions;

namespace YongAnGame.ModuleLib.Tests.Exceptions;

[TestClass]
public class SerializationExceptionTests
{
    [TestMethod]
    public void Constructor_Parameterless_HasNoInnerException()
    {
        SerializationException exception = new();

        Assert.IsNull(exception.InnerException);
    }

    [TestMethod]
    public void Constructor_Message_SetsMessage()
    {
        SerializationException exception = new("失败");

        Assert.AreEqual("失败", exception.Message);
        Assert.IsNull(exception.InnerException);
    }

    [TestMethod]
    public void Constructor_MessageAndInner_SetsBoth()
    {
        InvalidOperationException inner = new("原因");
        SerializationException exception = new("失败", inner);

        Assert.AreEqual("失败", exception.Message);
        Assert.AreSame(inner, exception.InnerException);
    }
}
