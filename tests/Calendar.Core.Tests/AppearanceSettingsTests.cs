using Calendar.Core.Services;
using Xunit;

namespace Calendar.Core.Tests;

/// <summary>表示（右ペイン・ステータスバー）とフォントの設定が保存・復元されること。</summary>
[Collection(FileWatchCollection.Name)]
public class AppearanceSettingsTests
{
    private static CalendarService CreateService(TempDirectory dir) =>
        new(new SettingsStore(dir.Path), new CalendarStore(TestData.TokyoResolver()));

    [Fact]
    public void 既定では右ペインとステータスバーを表示する()
    {
        using var dir = new TempDirectory();
        using var service = CreateService(dir);
        service.LoadSettings();

        Assert.True(service.ShowSidePane);
        Assert.True(service.ShowStatusBar);
        Assert.Equal(FontOptions.DefaultUi, service.UiFontFamily);
        Assert.Equal(FontOptions.DefaultEvent, service.EventFontFamily);
    }

    [Fact]
    public void 既定では独自のタイトルバーを使う()
    {
        using var dir = new TempDirectory();
        using var service = CreateService(dir);
        service.LoadSettings();

        Assert.True(service.UseCustomTitleBar);
    }

    [Fact]
    public void タイトルバーの方式は次回起動へ引き継がれる()
    {
        using var dir = new TempDirectory();

        using (var service = CreateService(dir))
        {
            service.LoadSettings();
            service.UseCustomTitleBar = false;
        }

        using var reopened = CreateService(dir);
        reopened.LoadSettings();

        Assert.False(reopened.UseCustomTitleBar);
    }

    [Fact]
    public void 表示とフォントの設定は次回起動へ引き継がれる()
    {
        using var dir = new TempDirectory();

        using (var service = CreateService(dir))
        {
            service.LoadSettings();
            service.ShowSidePane = false;
            service.ShowStatusBar = false;
            service.UiFontFamily = "Meiryo UI";
            service.EventFontFamily = "Segoe UI";
        }

        using var reopened = CreateService(dir);
        reopened.LoadSettings();

        Assert.False(reopened.ShowSidePane);
        Assert.False(reopened.ShowStatusBar);
        Assert.Equal("Meiryo UI", reopened.UiFontFamily);
        Assert.Equal("Segoe UI", reopened.EventFontFamily);
    }

    [Fact]
    public void 空のフォント指定はシステム既定として扱う()
    {
        using var dir = new TempDirectory();
        using var service = CreateService(dir);
        service.LoadSettings();

        service.UiFontFamily = "   ";

        Assert.Equal(FontOptions.System, service.UiFontFamily);
        Assert.Equal(string.Empty, FontOptions.Normalize(null));
    }
}
