using Calendar.Core.Services;
using Xunit;

namespace Calendar.Core.Tests;

/// <summary>ウィンドウのアイコンの選択肢と、読み込むファイルの解決。</summary>
[Collection(FileWatchCollection.Name)]
public class AppIconTests
{
    private static readonly string Assets = Path.Combine("app", "Assets");

    private static CalendarService CreateService(TempDirectory dir) =>
        new(new SettingsStore(dir.Path), new CalendarStore(TestData.TokyoResolver()));

    [Fact]
    public void 既定はLoCalライト()
    {
        using var dir = new TempDirectory();
        using var service = CreateService(dir);
        service.LoadSettings();

        Assert.Equal(AppIcons.DefaultId, service.AppIconId);
        Assert.Equal("Lo-Cal ライト", service.AppIcon.Name);
        Assert.Equal("calendar-mist.ico", service.AppIcon.FileName);
    }

    [Fact]
    public void 選んだアイコンは次回起動へ引き継がれる()
    {
        using var dir = new TempDirectory();
        using (var service = CreateService(dir))
        {
            service.LoadSettings();
            service.AppIconId = "lo-cal-dark";
        }

        using var reopened = CreateService(dir);
        reopened.LoadSettings();

        Assert.Equal("lo-cal-dark", reopened.AppIconId);
        Assert.Equal("calendar.ico", reopened.AppIcon.FileName);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("unknown")]
    public void 未知のIDは既定として扱う(string? id)
    {
        Assert.Same(AppIcons.Default, AppIcons.Resolve(id));
    }

    [Fact]
    public void IDの大文字小文字は区別しない()
    {
        Assert.Equal("lo-cal-dark", AppIcons.Resolve("LO-CAL-DARK").Id);
    }

    [Fact]
    public void 選択肢のIDとファイル名は重複しない()
    {
        Assert.Equal(AppIcons.All.Count, AppIcons.All.Select(o => o.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(AppIcons.All.Count, AppIcons.All.Select(o => o.FileName).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void 選んだファイルがあればそのパスを返す()
    {
        var path = AppIcons.ResolvePath("lo-cal-dark", Assets, _ => true);

        Assert.Equal(Path.Combine(Assets, "calendar.ico"), path);
    }

    [Fact]
    public void 選んだファイルが無ければ既定のファイルに戻す()
    {
        var path = AppIcons.ResolvePath("lo-cal-dark", Assets, p => p.EndsWith("calendar-mist.ico", StringComparison.Ordinal));

        Assert.Equal(Path.Combine(Assets, "calendar-mist.ico"), path);
    }

    [Fact]
    public void 既定のファイルも無ければほかの選択肢を使う()
    {
        // 古い出力など、灰紫のファイルが無い環境でも exe と同じ紫のアイコンは出す。
        var path = AppIcons.ResolvePath(null, Assets, p => p.EndsWith("calendar.ico", StringComparison.Ordinal));

        Assert.Equal(Path.Combine(Assets, "calendar.ico"), path);
    }

    [Fact]
    public void どちらも無ければnullを返す()
    {
        Assert.Null(AppIcons.ResolvePath("lo-cal-dark", Assets, _ => false));
        Assert.Null(AppIcons.ResolvePath(null, Assets, _ => false));
    }

    [Fact]
    public void ピン留めのアイコンはicoの先頭のアイコンを指す()
    {
        Assert.Equal(@"C:\Program Files\Calendar\Assets\calendar-mist.ico,0",
            AppIcons.RelaunchIconResource(@"C:\Program Files\Calendar\Assets\calendar-mist.ico"));
    }

    [Fact]
    public void ピン留めから起動するコマンドはパスを引用符で囲む()
    {
        Assert.Equal("\"C:\\Program Files\\Calendar\\Calendar.exe\"",
            AppIcons.RelaunchCommand(@"C:\Program Files\Calendar\Calendar.exe"));
    }

    [Fact]
    public void AppUserModelIDは128文字以内で空白を含まない()
    {
        foreach (var id in AppIcons.All.Select(o => o.AppUserModelId).Prepend(AppIcons.AppUserModelId))
        {
            Assert.InRange(id.Length, 1, 128);
            Assert.DoesNotContain(' ', id);
        }
    }

    [Fact]
    public void 既定のアイコンはこれまでのAppUserModelIDを使う()
    {
        // 既存のピン留めとインストーラーのショートカットにつながる ID。
        Assert.Equal("dlpd.me.LoCal.Calendar", AppIcons.AppUserModelId);
        Assert.Equal(AppIcons.AppUserModelId, AppIcons.Default.AppUserModelId);
    }

    [Fact]
    public void AppUserModelIDはアイコンごとに異なる()
    {
        // 同じ ID だと、タスクバーがその ID のショートカットのアイコンでボタンを描き、切り替わらない。
        var ids = AppIcons.All.Select(o => o.AppUserModelId).ToList();
        Assert.Equal(ids.Count, ids.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal("dlpd.me.LoCal.Calendar.Dark", AppIcons.Resolve("lo-cal-dark").AppUserModelId);
    }

    [Fact]
    public void 選んだファイルが無いときは実際に使う選択肢のIDを返す()
    {
        var resolved = AppIcons.ResolveAvailable(
            "lo-cal-dark", Assets, p => p.EndsWith("calendar-mist.ico", StringComparison.Ordinal));

        Assert.NotNull(resolved);
        Assert.Equal(AppIcons.DefaultId, resolved.Value.Option.Id);
        Assert.Equal(Path.Combine(Assets, "calendar-mist.ico"), resolved.Value.Path);
    }

    [Fact]
    public void ファイルが1つも無ければResolveAvailableはnull()
    {
        Assert.Null(AppIcons.ResolveAvailable("lo-cal-dark", Assets, _ => false));
    }
}
