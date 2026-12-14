using Calendar.Core.Ics;
using Calendar.Core.Models;
using Calendar.Core.Services;
using Xunit;

namespace Calendar.Core.Tests;

public class PeriodSyncTests
{
    private static IReadOnlyList<CalendarEvent> Parse(params string[] events) =>
        IcsParser.Parse(TestData.Calendar(events), "src").Events;

    private static string Ev(string uid, string start, string end, string summary = "予定") =>
        TestData.SimpleEvent(uid, start, end, summary);

    private static List<CalendarEvent> Sync(IReadOnlyList<CalendarEvent> existing, IReadOnlyList<CalendarEvent> incoming) =>
        CalendarService.SyncWithinPeriod(existing, incoming, "src", TestData.TokyoResolver());

    [Fact]
    public void 期間は取り込む予定の始期から終期になる()
    {
        var incoming = Parse(
            Ev("a@x", "20261105T100000", "20261105T110000"),
            Ev("b@x", "20261120T090000", "20261120T180000"));

        var period = CalendarService.SyncPeriodOf(incoming, TestData.TokyoResolver());

        Assert.NotNull(period);
        Assert.Equal(new DateTime(2026, 11, 5, 10, 0, 0), period!.Value.Start.DateTime);
        Assert.Equal(new DateTime(2026, 11, 20, 18, 0, 0), period.Value.End.DateTime);
    }

    [Fact]
    public void 期間内で消えた予定は削除される()
    {
        var existing = Parse(
            Ev("a@x", "20261105T100000", "20261105T110000"),
            Ev("gone@x", "20261110T100000", "20261110T110000"),
            Ev("b@x", "20261120T090000", "20261120T180000"));
        var incoming = Parse(
            Ev("a@x", "20261105T100000", "20261105T110000"),
            Ev("b@x", "20261120T090000", "20261120T180000"));

        var result = Sync(existing, incoming);

        Assert.Equal(new[] { "a@x", "b@x" }, result.Select(e => e.Uid));
    }

    [Fact]
    public void 期間外の予定は残る()
    {
        var existing = Parse(
            Ev("before@x", "20261001T100000", "20261001T110000"),
            Ev("inside@x", "20261110T100000", "20261110T110000"),
            Ev("after@x", "20261201T100000", "20261201T110000"));
        var incoming = Parse(
            Ev("a@x", "20261105T100000", "20261105T110000"),
            Ev("b@x", "20261120T090000", "20261120T180000"));

        var result = Sync(existing, incoming);

        Assert.Equal(new[] { "before@x", "a@x", "b@x", "after@x" }, result.Select(e => e.Uid));
    }

    [Fact]
    public void 期間内の予定は追加と更新が反映される()
    {
        var existing = Parse(Ev("a@x", "20261105T100000", "20261105T110000", "旧"));
        var incoming = Parse(
            Ev("a@x", "20261105T100000", "20261105T110000", "新"),
            Ev("new@x", "20261106T100000", "20261106T110000", "追加"));

        var result = Sync(existing, incoming);

        Assert.Equal(new[] { "新", "追加" }, result.Select(e => e.Summary));
    }

    [Fact]
    public void 期間外にあった予定も同じUIDなら取り込む側で置き換わる()
    {
        var existing = Parse(Ev("moved@x", "20261001T100000", "20261001T110000", "移動前"));
        var incoming = Parse(Ev("moved@x", "20261105T100000", "20261105T110000", "移動後"));

        var result = Sync(existing, incoming);

        var e = Assert.Single(result);
        Assert.Equal("移動後", e.Summary);
    }

    [Fact]
    public void 期間の終期ちょうどに始まる予定は期間外になる()
    {
        var existing = Parse(Ev("edge@x", "20261105T110000", "20261105T120000"));
        var incoming = Parse(Ev("a@x", "20261105T100000", "20261105T110000"));

        var result = Sync(existing, incoming);

        Assert.Equal(new[] { "a@x", "edge@x" }, result.Select(e => e.Uid));
    }

    [Fact]
    public void 終日予定も期間の判定に含まれる()
    {
        var existing = Parse(
            "UID:allday@x\r\nDTSTART;VALUE=DATE:20261110\r\nDTEND;VALUE=DATE:20261111\r\nSUMMARY:終日");
        var incoming = Parse(
            "UID:holiday-a@x\r\nDTSTART;VALUE=DATE:20261101\r\nDTEND;VALUE=DATE:20261102\r\nSUMMARY:A",
            "UID:holiday-b@x\r\nDTSTART;VALUE=DATE:20261130\r\nDTEND;VALUE=DATE:20261201\r\nSUMMARY:B");

        var result = Sync(existing, incoming);

        Assert.DoesNotContain(result, e => e.Uid == "allday@x");
    }

    [Fact]
    public void タイムゾーンが異なっても同じ瞬間で比較する()
    {
        // 2026-11-05 01:30Z は東京の 10:30。期間（東京 10:00〜11:00）内に入る。
        var existing = Parse("UID:utc@x\r\nDTSTART:20261105T013000Z\r\nDTEND:20261105T020000Z\r\nSUMMARY:UTC");
        var incoming = Parse(Ev("a@x", "20261105T100000", "20261105T110000"));

        var result = Sync(existing, incoming);

        Assert.Equal(new[] { "a@x" }, result.Select(e => e.Uid));
    }

    [Fact]
    public void 期間より前に始まる繰り返し予定は期間外として残る()
    {
        var existing = Parse(
            "UID:weekly@x\r\nDTSTART:20261001T090000\r\nDTEND:20261001T100000\r\nRRULE:FREQ=WEEKLY\r\nSUMMARY:週次");
        var incoming = Parse(
            Ev("a@x", "20261105T100000", "20261105T110000"),
            Ev("b@x", "20261120T090000", "20261120T180000"));

        var result = Sync(existing, incoming);

        Assert.Contains(result, e => e.Uid == "weekly@x");
    }

    [Fact]
    public void 予定が空の購読ファイルでは何も変えない()
    {
        var existing = Parse(Ev("a@x", "20261105T100000", "20261105T110000"));

        var result = Sync(existing, Array.Empty<CalendarEvent>());

        Assert.Equal(new[] { "a@x" }, result.Select(e => e.Uid));
    }

    [Fact]
    public void 同じUIDの例外回も一式で置き換わる()
    {
        var existing = Parse(
            "UID:r@x\r\nDTSTART:20261102T090000\r\nDTEND:20261102T100000\r\nRRULE:FREQ=DAILY;COUNT=5\r\nSUMMARY:日次",
            "UID:r@x\r\nRECURRENCE-ID:20261103T090000\r\nDTSTART:20261103T150000\r\nDTEND:20261103T160000\r\nSUMMARY:例外");
        var incoming = Parse(
            "UID:r@x\r\nDTSTART:20261102T090000\r\nDTEND:20261102T100000\r\nRRULE:FREQ=DAILY;COUNT=5\r\nSUMMARY:日次");

        var result = Sync(existing, incoming);

        var e = Assert.Single(result);
        Assert.Null(e.RecurrenceId);
    }
}
