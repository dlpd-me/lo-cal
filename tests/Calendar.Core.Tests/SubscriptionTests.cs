using Calendar.Core.Models;
using Calendar.Core.Services;
using Xunit;

namespace Calendar.Core.Tests;

internal sealed class TempDirectory : IDisposable
{
    public TempDirectory()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "calendar-tests", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string File(string name) => System.IO.Path.Combine(Path, name);

    /// <summary>外部プログラムを模した Atomic Replace（tmp 出力 → 置換）。</summary>
    public void WriteAtomic(string name, string content)
    {
        var target = File(name);
        var temp = target + ".tmp";
        System.IO.File.WriteAllText(temp, content);

        // 監視側が読み取り中だと置換に失敗しうるため、実運用と同じく再試行する。
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                if (System.IO.File.Exists(target))
                {
                    System.IO.File.Replace(temp, target, null, ignoreMetadataErrors: true);
                }
                else
                {
                    System.IO.File.Move(temp, target);
                }

                return;
            }
            catch (IOException) when (attempt < 5)
            {
                Thread.Sleep(50 * (attempt + 1));
            }
        }
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // テスト後始末の失敗は無視する。
        }
    }
}

internal static class Wait
{
    public static async Task<bool> UntilAsync(Func<bool> condition, int timeoutMs = 10000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            if (condition())
            {
                return true;
            }

            await Task.Delay(50);
        }

        return condition();
    }
}

/// <summary>
/// ファイル監視を伴うテストの並列実行を止める。
/// FileSystemWatcher とタイマーに依存するため、同時実行すると負荷で揺らぐ。
/// </summary>
[CollectionDefinition(FileWatchCollection.Name, DisableParallelization = true)]
public sealed class FileWatchCollection
{
    public const string Name = "file-watch";
}

/// <summary>マスタ ICS の読み込み（表示の元になるファイル）。マスタは監視せず、書いた側が読み直す。</summary>
[Collection(FileWatchCollection.Name)]
public class MasterLoadTests
{
    private static IcsSubscriptionService CreateService(CalendarStore store) => new(store)
    {
        DebounceInterval = TimeSpan.FromMilliseconds(100),
        PollInterval = TimeSpan.FromMilliseconds(500),
    };

    private static CalendarSource MasterSource(string path) => new()
    {
        Id = "src",
        Name = "テスト",
        Path = path,
    };

    [Fact]
    public async Task 監視開始時にマスタを読み込む()
    {
        using var dir = new TempDirectory();
        dir.WriteAtomic("master.ics", TestData.Calendar(TestData.SimpleEvent()));

        var store = new CalendarStore(TestData.TokyoResolver());
        using var service = CreateService(store);
        await service.SubscribeAsync(MasterSource(dir.File("master.ics")));

        Assert.Single(store.GetSnapshot("src")!.Groups);
    }

    [Fact]
    public async Task 読み直すとマスタの更新が反映される()
    {
        using var dir = new TempDirectory();
        dir.WriteAtomic("master.ics", TestData.Calendar(TestData.SimpleEvent()));

        var store = new CalendarStore(TestData.TokyoResolver());
        using var service = CreateService(store);
        await service.SubscribeAsync(MasterSource(dir.File("master.ics")));

        dir.WriteAtomic("master.ics", TestData.Calendar(
            TestData.SimpleEvent(start: "20260910T110000", end: "20260910T120000", sequence: 1)));

        // マスタはアプリしか書かないため監視しない。書いた側が読み直す。
        await service.ReloadAsync("src");

        var group = store.GetSnapshot("src")!.Groups["event-001@example.local"];
        Assert.Equal(new DateTime(2026, 9, 10, 11, 0, 0), group.Master.Start.Value);
        Assert.Single(store.GetSnapshot("src")!.Groups);
    }

    [Fact]
    public async Task マスタから消えた予定は表示からも消える()
    {
        using var dir = new TempDirectory();
        dir.WriteAtomic("master.ics", TestData.Calendar(
            TestData.SimpleEvent("a@example.local"), TestData.SimpleEvent("b@example.local")));

        var store = new CalendarStore(TestData.TokyoResolver());
        using var service = CreateService(store);
        await service.SubscribeAsync(MasterSource(dir.File("master.ics")));
        Assert.Equal(2, store.GetSnapshot("src")!.Groups.Count);

        dir.WriteAtomic("master.ics", TestData.Calendar(TestData.SimpleEvent("a@example.local")));
        await service.ReloadAsync("src");

        Assert.Single(store.GetSnapshot("src")!.Groups);
        Assert.False(store.GetSnapshot("src")!.Groups.ContainsKey("b@example.local"));
    }

    [Fact]
    public async Task 解析エラー時は直前の表示を保持しエラーを通知する()
    {
        using var dir = new TempDirectory();
        dir.WriteAtomic("master.ics", TestData.Calendar(TestData.SimpleEvent()));

        var store = new CalendarStore(TestData.TokyoResolver());
        using var service = CreateService(store);
        var errors = new List<SourceErrorEventArgs>();
        service.Error += (_, e) => errors.Add(e);
        await service.SubscribeAsync(MasterSource(dir.File("master.ics")));

        // 書き込み途中の壊れたファイルを掴んだ想定。
        dir.WriteAtomic("master.ics", "BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nUID:broken\r\nDTSTART:2026");
        await service.ReloadAsync("src");

        Assert.NotEmpty(errors);
        Assert.Single(store.GetSnapshot("src")!.Groups);
        Assert.Equal("event-001@example.local", store.GetSnapshot("src")!.Groups.Keys.Single());

        // 正常なファイルに戻れば次の読み込みで復帰する。
        dir.WriteAtomic("master.ics", TestData.Calendar(
            TestData.SimpleEvent("a@example.local"), TestData.SimpleEvent("b@example.local")));
        await service.ReloadAsync("src");

        Assert.Equal(2, store.GetSnapshot("src")!.Groups.Count);
    }

    [Fact]
    public async Task 内容が変わらなければ再読み込みしない()
    {
        using var dir = new TempDirectory();
        var ics = TestData.Calendar(TestData.SimpleEvent());
        dir.WriteAtomic("master.ics", ics);

        var store = new CalendarStore(TestData.TokyoResolver());
        using var service = CreateService(store);
        var loaded = 0;
        service.Loaded += (_, _) => Interlocked.Increment(ref loaded);
        await service.SubscribeAsync(MasterSource(dir.File("master.ics")));
        Assert.Equal(1, loaded);

        // 内容が同じファイルを書き直しても、ハッシュ一致で再解析しない（要求 7）。
        dir.WriteAtomic("master.ics", ics);
        await service.ReloadAsync("src");
        await Task.Delay(800);

        Assert.Equal(1, loaded);
    }

    [Fact]
    public async Task マスタが無くても購読開始は失敗しない()
    {
        using var dir = new TempDirectory();

        var store = new CalendarStore(TestData.TokyoResolver());
        using var service = CreateService(store);
        await service.SubscribeAsync(MasterSource(dir.File("missing.ics")));

        Assert.Empty(store.GetSnapshot("src")!.Groups);

        // 後からファイルが作られたら、読み直しで反映される。
        dir.WriteAtomic("missing.ics", TestData.Calendar(TestData.SimpleEvent()));
        await service.ReloadAsync("src");

        Assert.Single(store.GetSnapshot("src")!.Groups);
    }

    [Fact]
    public async Task 購読ファイルの更新でImportRequestedが発火する()
    {
        using var dir = new TempDirectory();
        dir.WriteAtomic("master.ics", TestData.Calendar());
        dir.WriteAtomic("watched.ics", TestData.Calendar(TestData.SimpleEvent()));

        var store = new CalendarStore(TestData.TokyoResolver());
        using var service = CreateService(store);
        var requested = 0;
        service.ImportRequested += (_, _) => Interlocked.Increment(ref requested);

        await service.SubscribeAsync(new CalendarSource
        {
            Id = "src",
            Name = "購読あり",
            Path = dir.File("master.ics"),
            WatchPath = dir.File("watched.ics"),
        });

        dir.WriteAtomic("watched.ics", TestData.Calendar(
            TestData.SimpleEvent(), TestData.SimpleEvent("b@example.local")));

        Assert.True(await Wait.UntilAsync(() => requested > 0), "購読ファイルの更新が検知されませんでした。");
    }
}
