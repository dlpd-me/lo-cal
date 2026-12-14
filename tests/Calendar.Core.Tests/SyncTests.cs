using Calendar.Core.Ics;
using Calendar.Core.Models;
using Calendar.Core.Services;
using Xunit;

namespace Calendar.Core.Tests;

public class SyncTests
{
    private static SourceSnapshot Snapshot(string ics) =>
        SourceSnapshot.Build("src", IcsParser.Parse(ics, "src").Events, Fnv1a.Compute(ics));

    [Fact]
    public void 同一UIDの更新は追加ではなく上書きになる()
    {
        var store = new CalendarStore(TestData.TokyoResolver());

        store.Update(Snapshot(TestData.Calendar(TestData.SimpleEvent())));
        var changes = store.Update(Snapshot(TestData.Calendar(
            TestData.SimpleEvent(start: "20260910T110000", end: "20260910T120000", sequence: 1))));

        var snapshot = store.GetSnapshot("src")!;
        Assert.Single(snapshot.Groups);
        Assert.Equal(new DateTime(2026, 9, 10, 11, 0, 0),
            snapshot.Groups["event-001@example.local"].Master.Start.Value);
        Assert.Equal(new[] { "event-001@example.local" }, changes.Updated);
        Assert.Empty(changes.Added);
    }

    [Fact]
    public void ICSから消えたUIDは削除される()
    {
        var store = new CalendarStore(TestData.TokyoResolver());
        store.Update(Snapshot(TestData.Calendar(
            TestData.SimpleEvent("a@example.local"),
            TestData.SimpleEvent("b@example.local"))));

        var changes = store.Update(Snapshot(TestData.Calendar(TestData.SimpleEvent("a@example.local"))));

        Assert.Equal(new[] { "b@example.local" }, changes.Removed);
        Assert.Single(store.GetSnapshot("src")!.Groups);
    }

    [Fact]
    public void 同一ファイル内で古いSEQUENCEは新しい情報を上書きしない()
    {
        var ics = TestData.Calendar(
            TestData.SimpleEvent(start: "20260910T110000", end: "20260910T120000", summary: "新", sequence: 5),
            TestData.SimpleEvent(start: "20260910T100000", end: "20260910T110000", summary: "旧", sequence: 2));

        var snapshot = Snapshot(ics);

        Assert.Equal("新", snapshot.Groups["event-001@example.local"].Master.Summary);
        Assert.Equal(5, snapshot.Groups["event-001@example.local"].Master.Sequence);
    }

    [Fact]
    public void SEQUENCEが同じならLAST_MODIFIEDが新しい方を採用する()
    {
        var older = "UID:x@example.local\r\nDTSTART:20260910T100000\r\nDTEND:20260910T110000\r\n" +
                    "SUMMARY:旧\r\nSEQUENCE:1\r\nLAST-MODIFIED:20260901T000000Z";
        var newer = "UID:x@example.local\r\nDTSTART:20260910T120000\r\nDTEND:20260910T130000\r\n" +
                    "SUMMARY:新\r\nSEQUENCE:1\r\nLAST-MODIFIED:20260905T000000Z";

        var snapshot = Snapshot(TestData.Calendar(newer, older));

        Assert.Equal("新", snapshot.Groups["x@example.local"].Master.Summary);
    }

    [Fact]
    public void 内容が同じなら差分は空になる()
    {
        var store = new CalendarStore(TestData.TokyoResolver());
        var ics = TestData.Calendar(TestData.SimpleEvent());

        store.Update(Snapshot(ics));
        var changes = store.Update(Snapshot(ics));

        Assert.True(changes.IsEmpty);
    }

    [Fact]
    public void 変更が無いときはChangedイベントが発火しない()
    {
        var store = new CalendarStore(TestData.TokyoResolver());
        var ics = TestData.Calendar(TestData.SimpleEvent());
        var raised = 0;
        store.Changed += (_, _) => raised++;

        store.Update(Snapshot(ics));
        store.Update(Snapshot(ics));

        Assert.Equal(1, raised);
    }

    [Fact]
    public void 複数ソースの予定をまとめて取得できる()
    {
        var store = new CalendarStore(TestData.TokyoResolver());
        store.Update(SourceSnapshot.Build("work",
            IcsParser.Parse(TestData.Calendar(TestData.SimpleEvent("w@example.local", summary: "仕事")), "work").Events));
        store.Update(SourceSnapshot.Build("private",
            IcsParser.Parse(TestData.Calendar(
                TestData.SimpleEvent("p@example.local", start: "20260910T190000",
                    end: "20260910T200000", summary: "私用")), "private").Events));

        var all = store.GetOccurrences(
            new DateTimeOffset(new DateTime(2026, 9, 10), TimeSpan.FromHours(9)),
            new DateTimeOffset(new DateTime(2026, 9, 11), TimeSpan.FromHours(9)));
        var onlyWork = store.GetOccurrences(
            new DateTimeOffset(new DateTime(2026, 9, 10), TimeSpan.FromHours(9)),
            new DateTimeOffset(new DateTime(2026, 9, 11), TimeSpan.FromHours(9)),
            id => id == "work");

        Assert.Equal(2, all.Count);
        Assert.Equal(new[] { "仕事", "私用" }, all.Select(o => o.Summary));
        Assert.Single(onlyWork);
    }

    [Fact]
    public void ソースを削除すると予定も消える()
    {
        var store = new CalendarStore(TestData.TokyoResolver());
        store.Update(Snapshot(TestData.Calendar(TestData.SimpleEvent())));

        store.Remove("src");

        Assert.Equal(0, store.EventCount);
    }

    [Fact]
    public void マスタ不在でも例外回だけで表示できる()
    {
        var ics = TestData.Calendar(
            "UID:orphan@example.local\r\nRECURRENCE-ID:20260910T100000\r\n" +
            "DTSTART:20260910T140000\r\nDTEND:20260910T150000\r\nSUMMARY:例外回のみ");

        var snapshot = Snapshot(ics);
        var occurrences = RecurrenceExpander.Expand(
            snapshot.Groups.Values.Single(),
            new DateTimeOffset(new DateTime(2026, 9, 1), TimeSpan.FromHours(9)),
            new DateTimeOffset(new DateTime(2026, 10, 1), TimeSpan.FromHours(9)),
            TestData.TokyoResolver());

        Assert.Single(occurrences);
        Assert.Equal("例外回のみ", occurrences[0].Summary);
    }

    [Fact]
    public void UIDキーのマージで重複せず上書きされる()
    {
        var existing = IcsParser.Parse(TestData.Calendar(TestData.SimpleEvent()), "local").Events;
        var incoming = IcsParser.Parse(
            TestData.Calendar(TestData.SimpleEvent(start: "20260910T110000", end: "20260910T120000", sequence: 1)),
            "local").Events;

        var merged = CalendarService.MergeByUid(existing, incoming, "local");

        Assert.Single(merged);
        Assert.Equal(new DateTime(2026, 9, 10, 11, 0, 0), merged[0].Start.Value);
    }

    [Fact]
    public void マージでは古い世代が新しい情報を壊さない()
    {
        var existing = IcsParser.Parse(
            TestData.Calendar(TestData.SimpleEvent(summary: "新", sequence: 5)), "local").Events;
        var incoming = IcsParser.Parse(
            TestData.Calendar(TestData.SimpleEvent(summary: "旧", sequence: 1)), "local").Events;

        var merged = CalendarService.MergeByUid(existing, incoming, "local");

        Assert.Equal("新", merged[0].Summary);
    }

    [Fact]
    public void DTSTAMPが古くても同じSEQUENCEなら上書きされる()
    {
        // マスタの書き出しは DTSTAMP の無い予定に書き出し時刻を補う。購読側の DTSTAMP の方が
        // 古く見えても、それは世代の判断材料にしない。
        var existing = IcsParser.Parse(TestData.Calendar(
            TestData.SimpleEvent(summary: "旧").Replace("DTSTAMP:20260901T000000Z", "DTSTAMP:20261001T000000Z")),
            "local").Events;
        var incoming = IcsParser.Parse(TestData.Calendar(TestData.SimpleEvent(summary: "新")), "local").Events;

        var merged = CalendarService.MergeByUid(existing, incoming, "local");

        Assert.Equal("新", merged.Single().Summary);
    }

    [Fact]
    public void DTSTAMPの無い予定も同じUIDで上書きされる()
    {
        var existing = IcsParser.Parse(TestData.Calendar(TestData.SimpleEvent(summary: "旧")), "local").Events;
        var incoming = IcsParser.Parse(TestData.Calendar(
            TestData.SimpleEvent(summary: "新").Replace("DTSTAMP:20260901T000000Z\r\n", string.Empty)), "local").Events;

        var merged = CalendarService.MergeByUid(existing, incoming, "local");

        Assert.Equal("新", merged.Single().Summary);
    }

    [Fact]
    public void カテゴリだけの変更も更新として検出される()
    {
        var store = new CalendarStore(TestData.TokyoResolver());
        store.Update(Snapshot(TestData.Calendar(TestData.SimpleEvent(extra: "CATEGORIES:会議"))));

        var changes = store.Update(Snapshot(TestData.Calendar(TestData.SimpleEvent(extra: "CATEGORIES:外出"))));

        Assert.Equal(new[] { "event-001@example.local" }, changes.Updated);
    }
}
