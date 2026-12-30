using YongAnGame.ModuleLib.Features.Configs;

namespace YongAnGame.ModuleLib.Tests.Features;

[TestClass]
public class ConfigOptionsTests
{
    [TestMethod]
    public void Constructor_ValidPath_SetsModPath()
    {
        ConfigOptions options = new("Mods\\test_mod");

        Assert.AreEqual("Mods\\test_mod", options.ModPath);
    }

    [TestMethod]
    public void Constructor_Null_ThrowsArgumentNullException()
    {
        Assert.ThrowsExactly<ArgumentNullException>(() => new ConfigOptions(null!));
    }

    [TestMethod]
    [DataRow("", DisplayName = "空字符串")]
    [DataRow("   ", DisplayName = "空白")]
    public void Constructor_Blank_ThrowsArgumentException(string modPath)
    {
        Assert.ThrowsExactly<ArgumentException>(() => new ConfigOptions(modPath));
    }
}
