using System.Text;
using Calendar.Core.Models;
using Calendar.Core.Services;
using Xunit;

namespace Calendar.Core.Tests;

public class HolidayCsvTests
{
    [Fact]
    public void 内閣府形式のCSVを取り込む()
    {
        const string csv = "国民の祝日・休日月日,国民の祝日・休日名称\r\n" +
                           "2026/1/1,元日\r\n" +
                           "2026/9/21,敬老の日\r\n" +
                           "2026/9/22,国民の休日\r\n";

        var events = HolidayCsvImporter.Import(csv, "holiday");

        Assert.Equal(3, events.Count);
        Assert.All(events, e => Assert.True(e.IsAllDay));
        Assert.Equal("元日", events[0].Summary);
        Assert.Equal(new DateTime(2026, 1, 1), events[0].Start.Value);
        Assert.Equal(new DateTime(2026, 1, 2), events[0].End.Value);
        Assert.Equal("holiday-20260921@calendar.local", events[1].Uid);
    }

    [Fact]
    public void ShiftJISのCSVを文字化けせず取り込む()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var bytes = Encoding.GetEncoding(932).GetBytes("2026/9/21,敬老の日\r\n");
        var decoded = HolidayCsvImporter.DecodeText(bytes);

        var events = HolidayCsvImporter.Import(decoded, "holiday");

        Assert.Equal("敬老の日", events.Single().Summary);
    }

    [Theory]
    [InlineData("2026/9/21")]
    [InlineData("2026-09-21")]
    [InlineData("20260921")]
    public void 複数の日付書式を受け付ける(string dateText)
    {
        var events = HolidayCsvImporter.Import($"{dateText},敬老の日", "holiday");

        Assert.Equal(new DateTime(2026, 9, 21), events.Single().Start.Value);
    }

    [Fact]
    public void ヘッダ行や不正行は読み飛ばす()
    {
        const string csv = "日付,名称\r\n\r\nこれは行,不正\r\n2026/9/21,敬老の日\r\n";

        var events = HolidayCsvImporter.Import(csv, "holiday");

        Assert.Single(events);
    }

    [Fact]
    public void 引用符付きフィールドを扱える()
    {
        var events = HolidayCsvImporter.Import("\"2026/9/21\",\"敬老の日,祝\"", "holiday");

        Assert.Equal("敬老の日,祝", events.Single().Summary);
    }
}

public class EventColorTests
{
    private static CalendarEvent Event(string summary, params string[] categories) => new()
    {
        Uid = "x@example.local",
        Summary = summary,
        Categories = categories,
        Start = CalDateTime.FromFloating(new DateTime(2026, 9, 10, 10, 0, 0)),
        End = CalDateTime.FromFloating(new DateTime(2026, 9, 10, 11, 0, 0)),
    };

    [Fact]
    public void 規則が無ければカレンダーの色を使う()
    {
        var resolver = new EventColorResolver();

        Assert.Equal("#0067C0", resolver.Resolve(Event("定例会議"), "#0067C0"));
    }

    [Theory]
    [InlineData(KeywordMatch.Contains, "レビュー", "設計レビュー実施", true)]
    [InlineData(KeywordMatch.StartsWith, "【重要】", "【重要】締切", true)]
    [InlineData(KeywordMatch.StartsWith, "【重要】", "至急【重要】締切", false)]
    [InlineData(KeywordMatch.EndsWith, "会議", "定例会議", true)]
    [InlineData(KeywordMatch.EndsWith, "会議", "会議の準備", false)]
    public void キーワードの一致方法を切り替えられる(
        KeywordMatch match, string keyword, string summary, bool expected)
    {
        var resolver = new EventColorResolver(
            new[] { new KeywordColorRule { Keyword = keyword, Match = match, ColorHex = "#FF0000" } });

        var color = resolver.Resolve(Event(summary), "#0067C0");

        Assert.Equal(expected ? "#FF0000" : "#0067C0", color);
    }

    [Fact]
    public void カテゴリで色を割り当てる()
    {
        var resolver = new EventColorResolver(
            categoryRules: new[] { new CategoryColorRule { Category = "私用", ColorHex = "#0F7B0F" } });

        Assert.Equal("#0F7B0F", resolver.Resolve(Event("歯科", "私用"), "#0067C0"));
        Assert.Equal("#0067C0", resolver.Resolve(Event("定例", "仕事"), "#0067C0"));
    }

    [Fact]
    public void キーワードはカテゴリより優先される()
    {
        var resolver = new EventColorResolver(
            new[] { new KeywordColorRule { Keyword = "重要", ColorHex = "#FF0000" } },
            new[] { new CategoryColorRule { Category = "仕事", ColorHex = "#0F7B0F" } });

        Assert.Equal("#FF0000", resolver.Resolve(Event("重要な打合せ", "仕事"), "#0067C0"));
    }

    [Fact]
    public void 先に定義したキーワードが優先される()
    {
        var resolver = new EventColorResolver(new[]
        {
            new KeywordColorRule { Keyword = "会議", ColorHex = "#111111" },
            new KeywordColorRule { Keyword = "定例", ColorHex = "#222222" },
        });

        Assert.Equal("#111111", resolver.Resolve(Event("定例会議"), "#0067C0"));
    }
}

[Collection(FileWatchCollection.Name)]
public class CalendarServiceTests
{
    private static CalendarService CreateService(TempDirectory dir) =>
        new(new SettingsStore(dir.Path), new CalendarStore(TestData.TokyoResolver()));

    private static (DateTimeOffset From, DateTimeOffset To) September => (
        new DateTimeOffset(new DateTime(2026, 9, 1), TimeSpan.FromHours(9)),
        new DateTimeOffset(new DateTime(2026, 10, 1), TimeSpan.FromHours(9)));

    [Fact]
    public async Task カレンダーに予定を登録して一覧できる()
    {
        using var dir = new TempDirectory();
        using var service = CreateService(dir);
        await service.InitializeAsync();

        var calendar = await service.AddCalendarAsync("個人用");
        await service.UpsertEventAsync(calendar.Id, new CalendarEvent
        {
            Uid = "local-1@calendar.local",
            Summary = "打ち合わせ",
            Location = "喫茶店",
            Start = CalDateTime.FromFloating(new DateTime(2026, 9, 10, 10, 0, 0)),
            End = CalDateTime.FromFloating(new DateTime(2026, 9, 10, 11, 0, 0)),
        });

        var events = service.GetEvents(calendar.Id);

        Assert.Single(events);
        Assert.Equal("打ち合わせ", events[0].Summary);
        Assert.Equal("喫茶店", events[0].Location);
        Assert.True(File.Exists(calendar.Path));
    }

    [Fact]
    public async Task マスタはアプリ管理のディレクトリに作られる()
    {
        using var dir = new TempDirectory();
        using var service = CreateService(dir);
        await service.InitializeAsync();

        var calendar = await service.AddCalendarAsync("仕事用");

        var expected = System.IO.Path.Combine(dir.Path, "calendars");
        Assert.Equal(expected, System.IO.Path.GetDirectoryName(calendar.Path));
    }

    [Fact]
    public async Task 予定を削除できる()
    {
        using var dir = new TempDirectory();
        using var service = CreateService(dir);
        await service.InitializeAsync();
        var calendar = await service.AddCalendarAsync("個人用");
        await service.UpsertEventAsync(calendar.Id, new CalendarEvent
        {
            Uid = "local-1@calendar.local",
            Summary = "削除対象",
            Start = CalDateTime.FromFloating(new DateTime(2026, 9, 10, 10, 0, 0)),
            End = CalDateTime.FromFloating(new DateTime(2026, 9, 10, 11, 0, 0)),
        });

        await service.DeleteEventAsync(calendar.Id, "local-1@calendar.local");

        Assert.Empty(service.GetEvents(calendar.Id));
    }

    [Fact]
    public async Task 購読ファイルを増分更新で取り込む()
    {
        using var dir = new TempDirectory();
        dir.WriteAtomic("watched.ics", TestData.Calendar(TestData.SimpleEvent("a@example.local")));

        using var service = CreateService(dir);
        await service.InitializeAsync();
        var calendar = await service.AddCalendarAsync("購読", dir.File("watched.ics"));

        Assert.Single(service.GetEvents(calendar.Id));

        // 差分だけを含むファイルに置き換えても、既存の予定は残る。
        dir.WriteAtomic("watched.ics", TestData.Calendar(TestData.SimpleEvent("b@example.local")));
        await service.ImportFromSubscriptionAsync(calendar.Id);

        var uids = service.GetEvents(calendar.Id).Select(e => e.Uid).OrderBy(x => x).ToArray();
        Assert.Equal(new[] { "a@example.local", "b@example.local" }, uids);
    }

    [Fact]
    public async Task 同期方式では購読ファイルから消えた予定も削除される()
    {
        using var dir = new TempDirectory();
        dir.WriteAtomic("watched.ics", TestData.Calendar(
            TestData.SimpleEvent("a@example.local"), TestData.SimpleEvent("b@example.local")));

        using var service = CreateService(dir);
        await service.InitializeAsync();
        var calendar = await service.AddCalendarAsync(
            "購読", dir.File("watched.ics"), CalendarUpdateMode.Sync);

        Assert.Equal(2, service.GetEvents(calendar.Id).Count);

        dir.WriteAtomic("watched.ics", TestData.Calendar(TestData.SimpleEvent("a@example.local")));
        await service.ImportFromSubscriptionAsync(calendar.Id);

        Assert.Equal(new[] { "a@example.local" }, service.GetEvents(calendar.Id).Select(e => e.Uid));
    }

    [Fact]
    public async Task 期間内同期では期間内の予定だけが同期される()
    {
        using var dir = new TempDirectory();
        dir.WriteAtomic("watched.ics", TestData.Calendar(
            TestData.SimpleEvent("early@example.local", "20260901T100000", "20260901T110000"),
            TestData.SimpleEvent("mid@example.local", "20260915T100000", "20260915T110000"),
            TestData.SimpleEvent("late@example.local", "20260930T100000", "20260930T110000")));

        using var service = CreateService(dir);
        await service.InitializeAsync();
        var calendar = await service.AddCalendarAsync(
            "購読", dir.File("watched.ics"), CalendarUpdateMode.PeriodSync);
        Assert.Equal(3, service.GetEvents(calendar.Id).Count);

        // 9/10〜9/20 の差分ファイル。期間内の mid は消え、期間外の early / late は残る。
        dir.WriteAtomic("watched.ics", TestData.Calendar(
            TestData.SimpleEvent("new@example.local", "20260910T100000", "20260910T110000"),
            TestData.SimpleEvent("new2@example.local", "20260920T100000", "20260920T110000")));
        await service.ImportFromSubscriptionAsync(calendar.Id);

        var uids = service.GetEvents(calendar.Id).Select(e => e.Uid).ToArray();
        Assert.Equal(new[] { "early@example.local", "new@example.local", "new2@example.local", "late@example.local" }, uids);
    }

    [Fact]
    public async Task 増分更新でも同一UIDは上書き更新される()
    {
        using var dir = new TempDirectory();
        dir.WriteAtomic("watched.ics", TestData.Calendar(TestData.SimpleEvent(summary: "初回")));

        using var service = CreateService(dir);
        await service.InitializeAsync();
        var calendar = await service.AddCalendarAsync("購読", dir.File("watched.ics"));

        dir.WriteAtomic("watched.ics", TestData.Calendar(
            TestData.SimpleEvent(start: "20260910T110000", end: "20260910T120000",
                summary: "更新後", sequence: 1)));
        await service.ImportFromSubscriptionAsync(calendar.Id);

        var e = Assert.Single(service.GetEvents(calendar.Id));
        Assert.Equal("更新後", e.Summary);
        Assert.Equal(new DateTime(2026, 9, 10, 11, 0, 0), e.Start.Value);
    }

    [Fact]
    public async Task 増分更新はSEQUENCEもDTSTAMPも無い予定の変更を反映する()
    {
        // 不具合の再現: DTSTAMP の無い購読予定は、マスタへ書き出し時刻つきで保存されるため、
        // 次の取り込みで「既存の方が新しい」と判定され更新が捨てられていた。
        static string Event(string summary) =>
            $"UID:plain@example.local\r\nDTSTART:20260910T100000\r\nDTEND:20260910T110000\r\nSUMMARY:{summary}";

        using var dir = new TempDirectory();
        dir.WriteAtomic("watched.ics", TestData.Calendar(Event("初回")));

        using var service = CreateService(dir);
        await service.InitializeAsync();
        var calendar = await service.AddCalendarAsync("購読", dir.File("watched.ics"));

        dir.WriteAtomic("watched.ics", TestData.Calendar(Event("更新後")));
        await service.ImportFromSubscriptionAsync(calendar.Id, force: false);

        Assert.Equal("更新後", Assert.Single(service.GetEvents(calendar.Id)).Summary);
    }

    [Fact]
    public async Task 手動削除した予定は再起動しても復活しない()
    {
        using var dir = new TempDirectory();
        dir.WriteAtomic("watched.ics", TestData.Calendar(
            TestData.SimpleEvent("a@example.local"), TestData.SimpleEvent("b@example.local")));

        string sourceId;
        using (var first = CreateService(dir))
        {
            await first.InitializeAsync();
            var calendar = await first.AddCalendarAsync("購読", dir.File("watched.ics"));
            sourceId = calendar.Id;
            Assert.Equal(2, first.GetEvents(sourceId).Count);

            // 増分更新では自動削除されないため手動で消す。
            await first.DeleteEventAsync(sourceId, "b@example.local");
            Assert.Single(first.GetEvents(sourceId));
        }

        // 購読ファイルが変わっていなければ、再起動しても取り込み直さない。
        using var second = CreateService(dir);
        await second.InitializeAsync();

        Assert.Equal(new[] { "a@example.local" }, second.GetEvents(sourceId).Select(e => e.Uid));
    }

    [Fact]
    public async Task 更新日時とサイズが同じなら購読ファイルを読まない()
    {
        using var dir = new TempDirectory();
        var watched = dir.File("watched.ics");
        dir.WriteAtomic("watched.ics", TestData.Calendar(TestData.SimpleEvent("a@example.local")));
        var stamp = File.GetLastWriteTimeUtc(watched);

        string sourceId;
        using (var first = CreateService(dir))
        {
            await first.InitializeAsync();
            sourceId = (await first.AddCalendarAsync("購読", watched)).Id;
        }

        // 内容だけ差し替え、更新日時とサイズは取り込み時と同じに揃える。
        // 一次判定でファイルを読まずに終えるため、この変更は反映されない。
        var altered = TestData.Calendar(TestData.SimpleEvent("z@example.local"));
        Assert.Equal(new FileInfo(watched).Length, System.Text.Encoding.UTF8.GetByteCount(altered));
        File.WriteAllText(watched, altered);
        File.SetLastWriteTimeUtc(watched, stamp);

        using var second = CreateService(dir);
        await second.InitializeAsync();

        Assert.Equal(new[] { "a@example.local" }, second.GetEvents(sourceId).Select(e => e.Uid));

        // 手動の取り込みは強制なので、そのときは読み直して反映される。
        await second.ImportFromSubscriptionAsync(sourceId);
        var uids = second.GetEvents(sourceId).Select(e => e.Uid).OrderBy(x => x).ToArray();
        Assert.Equal(new[] { "a@example.local", "z@example.local" }, uids);
    }

    [Fact]
    public async Task 購読ファイルが更新されれば再起動時に取り込む()
    {
        using var dir = new TempDirectory();
        dir.WriteAtomic("watched.ics", TestData.Calendar(TestData.SimpleEvent("a@example.local")));

        string sourceId;
        using (var first = CreateService(dir))
        {
            await first.InitializeAsync();
            sourceId = (await first.AddCalendarAsync("購読", dir.File("watched.ics"))).Id;
        }

        dir.WriteAtomic("watched.ics", TestData.Calendar(
            TestData.SimpleEvent("a@example.local"), TestData.SimpleEvent("c@example.local")));

        using var second = CreateService(dir);
        await second.InitializeAsync();

        var uids = second.GetEvents(sourceId).Select(e => e.Uid).OrderBy(x => x).ToArray();
        Assert.Equal(new[] { "a@example.local", "c@example.local" }, uids);
    }

    [Fact]
    public async Task 購読ファイルの更新方式を後から変更できる()
    {
        using var dir = new TempDirectory();
        dir.WriteAtomic("watched.ics", TestData.Calendar(TestData.SimpleEvent("a@example.local")));

        using var service = CreateService(dir);
        await service.InitializeAsync();
        var calendar = await service.AddCalendarAsync("購読", dir.File("watched.ics"));
        await service.UpsertEventAsync(calendar.Id, new CalendarEvent
        {
            Uid = "manual@calendar.local",
            Summary = "手入力",
            Start = CalDateTime.FromFloating(new DateTime(2026, 9, 11, 10, 0, 0)),
            End = CalDateTime.FromFloating(new DateTime(2026, 9, 11, 11, 0, 0)),
        });
        Assert.Equal(2, service.GetEvents(calendar.Id).Count);

        // 同期へ切り替えると購読ファイルの内容で全置換される。
        await service.SetSubscriptionAsync(calendar.Id, dir.File("watched.ics"), CalendarUpdateMode.Sync);

        Assert.Equal(new[] { "a@example.local" }, service.GetEvents(calendar.Id).Select(e => e.Uid));
    }

    [Fact]
    public async Task 購読ファイルが壊れていてもマスタは保持される()
    {
        using var dir = new TempDirectory();
        dir.WriteAtomic("watched.ics", TestData.Calendar(TestData.SimpleEvent("a@example.local")));

        using var service = CreateService(dir);
        await service.InitializeAsync();
        var errors = new List<SourceErrorEventArgs>();
        service.Error += (_, e) => errors.Add(e);
        var calendar = await service.AddCalendarAsync("購読", dir.File("watched.ics"));

        dir.WriteAtomic("watched.ics", "BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nUID:broken");
        await service.ImportFromSubscriptionAsync(calendar.Id);

        Assert.Single(service.GetEvents(calendar.Id));
        Assert.NotEmpty(errors);
    }

    [Fact]
    public async Task ICSインポートはUIDが同じなら上書き更新になる()
    {
        using var dir = new TempDirectory();
        using var service = CreateService(dir);
        await service.InitializeAsync();
        var calendar = await service.AddCalendarAsync("取り込み先");

        dir.WriteAtomic("import1.ics", TestData.Calendar(TestData.SimpleEvent(summary: "初回")));
        await service.ImportIcsAsync(calendar.Id, dir.File("import1.ics"));

        dir.WriteAtomic("import2.ics", TestData.Calendar(
            TestData.SimpleEvent(start: "20260910T110000", end: "20260910T120000",
                summary: "更新後", sequence: 1)));
        await service.ImportIcsAsync(calendar.Id, dir.File("import2.ics"));

        var events = service.GetEvents(calendar.Id);

        Assert.Single(events);
        Assert.Equal("更新後", events[0].Summary);
    }

    [Fact]
    public async Task 祝日CSVを取り込むと祝日として判定できる()
    {
        using var dir = new TempDirectory();
        File.WriteAllText(dir.File("holidays.csv"), "2026/9/21,敬老の日\r\n2026/9/22,秋分の日\r\n");

        using var service = CreateService(dir);
        await service.InitializeAsync();
        var calendar = await service.AddCalendarAsync("祝日", isHolidayCalendar: true);

        var count = await service.ImportHolidayCsvAsync(calendar.Id, dir.File("holidays.csv"));

        Assert.Equal(2, count);
        Assert.Equal("敬老の日", service.GetHolidayName(new DateOnly(2026, 9, 21)));
        Assert.Null(service.GetHolidayName(new DateOnly(2026, 9, 23)));
    }

    [Fact]
    public async Task 設定は再起動後も復元される()
    {
        using var dir = new TempDirectory();
        dir.WriteAtomic("watched.ics", TestData.Calendar(TestData.SimpleEvent()));

        string sourceId;
        using (var first = CreateService(dir))
        {
            await first.InitializeAsync();
            var source = await first.AddCalendarAsync("仕事用", dir.File("watched.ics"));
            sourceId = source.Id;
            first.Theme = AppTheme.Dark;
            first.SidePaneWidth = 420;
        }

        using var second = CreateService(dir);
        await second.InitializeAsync();

        Assert.Equal(AppTheme.Dark, second.Theme);
        Assert.Equal(420, second.SidePaneWidth);
        var restored = Assert.Single(second.Sources);
        Assert.Equal(sourceId, restored.Id);
        Assert.Equal("仕事用", restored.Name);
        Assert.Equal(dir.File("watched.ics"), restored.WatchPath);
        Assert.Single(second.GetOccurrences(September.From, September.To));
    }

    [Fact]
    public async Task 色分け規則も再起動後に復元される()
    {
        using var dir = new TempDirectory();
        using (var first = CreateService(dir))
        {
            await first.InitializeAsync();
            first.SetColorRules(
                new[] { new KeywordColorRule { Keyword = "重要", Match = KeywordMatch.StartsWith, ColorHex = "#FF0000" } },
                new[] { new CategoryColorRule { Category = "私用", ColorHex = "#0F7B0F" } });
        }

        using var second = CreateService(dir);
        await second.InitializeAsync();

        var keyword = Assert.Single(second.KeywordColors);
        Assert.Equal("重要", keyword.Keyword);
        Assert.Equal(KeywordMatch.StartsWith, keyword.Match);
        Assert.Equal("#0F7B0F", Assert.Single(second.CategoryColors).ColorHex);
    }

    [Fact]
    public async Task 旧形式の設定は購読カレンダーへ移行される()
    {
        using var dir = new TempDirectory();
        dir.WriteAtomic("work.ics", TestData.Calendar(TestData.SimpleEvent()));
        var legacy = "{\"Sources\":[{\"Id\":\"legacy1\",\"Name\":\"仕事用\",\"Kind\":\"IcsFile\"," +
                     "\"Path\":" + System.Text.Json.JsonSerializer.Serialize(dir.File("work.ics")) +
                     ",\"ColorHex\":\"#0067C0\",\"IsVisible\":true,\"IsHolidayCalendar\":false}]}";
        File.WriteAllText(System.IO.Path.Combine(dir.Path, "settings.json"), legacy);

        using var service = CreateService(dir);
        await service.InitializeAsync();

        var source = Assert.Single(service.Sources);
        Assert.Equal(dir.File("work.ics"), source.WatchPath);
        Assert.Equal(System.IO.Path.Combine(dir.Path, "calendars"), System.IO.Path.GetDirectoryName(source.Path));
        // 起動時の取り込みでマスタへ反映される。
        Assert.Single(service.GetEvents(source.Id));
    }

    [Fact]
    public async Task 非表示にしたカレンダーは表示対象から外れる()
    {
        using var dir = new TempDirectory();
        dir.WriteAtomic("watched.ics", TestData.Calendar(TestData.SimpleEvent()));
        using var service = CreateService(dir);
        await service.InitializeAsync();
        var source = await service.AddCalendarAsync("仕事用", dir.File("watched.ics"));

        Assert.Single(service.GetOccurrences(September.From, September.To));

        service.SetVisibility(source.Id, false);

        Assert.Empty(service.GetOccurrences(September.From, September.To));
    }

    [Fact]
    public async Task カレンダーを削除するとマスタも消える()
    {
        using var dir = new TempDirectory();
        dir.WriteAtomic("watched.ics", TestData.Calendar(TestData.SimpleEvent()));
        using var service = CreateService(dir);
        await service.InitializeAsync();
        var source = await service.AddCalendarAsync("仕事用", dir.File("watched.ics"));
        var masterPath = source.Path;

        service.RemoveSource(source.Id);

        Assert.Empty(service.Sources);
        Assert.Equal(0, service.Store.EventCount);
        Assert.False(File.Exists(masterPath));
        // 購読元のファイルは削除しない。
        Assert.True(File.Exists(dir.File("watched.ics")));
    }
}
