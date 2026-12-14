using Calendar.Core.Services;
using Xunit;

namespace Calendar.Core.Tests;

public class TrayIconFilesTests
{
    [Fact]
    public void ライトのタスクバーには黒い線画()
    {
        Assert.Equal("calendar-tray-black.ico", TrayIconFiles.Choose(1));
    }

    [Fact]
    public void ダークのタスクバーには白い線画()
    {
        Assert.Equal("calendar-tray-white.ico", TrayIconFiles.Choose(0));
    }

    [Fact]
    public void 値が無ければダークとみなす()
    {
        // Windows 10 1809 以前には SystemUsesLightTheme が無く、タスクバーは常にダーク。
        Assert.Equal(TrayIconFiles.ForDarkTaskbar, TrayIconFiles.Choose(null));
    }

    [Theory]
    [InlineData("1")]
    [InlineData(1L)]
    public void 数値でない値はダークとみなす(object value)
    {
        Assert.Equal(TrayIconFiles.ForDarkTaskbar, TrayIconFiles.Choose(value));
    }
}
