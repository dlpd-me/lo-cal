using Calendar.Core.Ics;
using Calendar.Core.Models;
using Calendar.Core.Services;
using Xunit;

namespace Calendar.Core.Tests;

public class RecurrenceTests
{
    private static readonly TimeZoneResolver Tz = TestData.TokyoResolver();

    private static IReadOnlyList<DateTime> ExpandStarts(string veventBody, DateTime from, DateTime to)
    {
        var doc = IcsParser.Parse(TestData.Calendar(veventBody));
        var snapshot = SourceSnapshot.Build("src", doc.Events);
        var group = snapshot.Groups.Values.Single();

        var occurrences = RecurrenceExpander.Expand(
            group,
            new DateTimeOffset(from, TimeSpan.FromHours(9)),
            new DateTimeOffset(to, TimeSpan.FromHours(9)),
            Tz);

        return occurrences.Select(o => o.Start.DateTime).ToArray();
    }

    [Fact]
    public void FREQ_DAILYとCOUNTで回数が制限される()
    {
        var starts = ExpandStarts(
            TestData.SimpleEvent(extra: "RRULE:FREQ=DAILY;COUNT=5"),
            new DateTime(2026, 9, 1), new DateTime(2026, 12, 1));

        Assert.Equal(5, starts.Count);
        Assert.Equal(new DateTime(2026, 9, 10, 10, 0, 0), starts[0]);
        Assert.Equal(new DateTime(2026, 9, 14, 10, 0, 0), starts[4]);
    }

    [Fact]
    public void INTERVAL付きDAILYは間隔をあけて発生する()
    {
        var starts = ExpandStarts(
            TestData.SimpleEvent(extra: "RRULE:FREQ=DAILY;INTERVAL=3;COUNT=3"),
            new DateTime(2026, 9, 1), new DateTime(2026, 10, 1));

        Assert.Equal(
            new[]
            {
                new DateTime(2026, 9, 10, 10, 0, 0),
                new DateTime(2026, 9, 13, 10, 0, 0),
                new DateTime(2026, 9, 16, 10, 0, 0),
            },
            starts);
    }

    [Fact]
    public void FREQ_WEEKLYのBYDAYで複数曜日に発生する()
    {
        // 2026-09-10 は木曜。月・水に設定する。
        var starts = ExpandStarts(
            TestData.SimpleEvent(extra: "RRULE:FREQ=WEEKLY;BYDAY=MO,WE;COUNT=4"),
            new DateTime(2026, 9, 1), new DateTime(2026, 10, 15));

        Assert.Equal(4, starts.Count);
        Assert.All(starts, s => Assert.Contains(s.DayOfWeek, new[] { DayOfWeek.Monday, DayOfWeek.Wednesday }));
        Assert.Equal(new DateTime(2026, 9, 14, 10, 0, 0), starts[0]);
    }

    [Fact]
    public void 隔週のWEEKLYは1週飛ばす()
    {
        var starts = ExpandStarts(
            TestData.SimpleEvent(extra: "RRULE:FREQ=WEEKLY;INTERVAL=2;COUNT=3"),
            new DateTime(2026, 9, 1), new DateTime(2026, 11, 1));

        Assert.Equal(
            new[]
            {
                new DateTime(2026, 9, 10, 10, 0, 0),
                new DateTime(2026, 9, 24, 10, 0, 0),
                new DateTime(2026, 10, 8, 10, 0, 0),
            },
            starts);
    }

    [Fact]
    public void FREQ_MONTHLYは毎月同じ日に発生する()
    {
        var starts = ExpandStarts(
            TestData.SimpleEvent(extra: "RRULE:FREQ=MONTHLY;COUNT=3"),
            new DateTime(2026, 9, 1), new DateTime(2027, 1, 1));

        Assert.Equal(
            new[]
            {
                new DateTime(2026, 9, 10, 10, 0, 0),
                new DateTime(2026, 10, 10, 10, 0, 0),
                new DateTime(2026, 11, 10, 10, 0, 0),
            },
            starts);
    }

    [Fact]
    public void BYDAYの序数指定で第2月曜を表現できる()
    {
        var starts = ExpandStarts(
            TestData.SimpleEvent(start: "20260914T100000", end: "20260914T110000",
                extra: "RRULE:FREQ=MONTHLY;BYDAY=2MO;COUNT=3"),
            new DateTime(2026, 9, 1), new DateTime(2027, 1, 1));

        Assert.Equal(
            new[]
            {
                new DateTime(2026, 9, 14, 10, 0, 0),
                new DateTime(2026, 10, 12, 10, 0, 0),
                new DateTime(2026, 11, 9, 10, 0, 0),
            },
            starts);
    }

    [Fact]
    public void BYDAYの負の序数で最終金曜を表現できる()
    {
        var starts = ExpandStarts(
            TestData.SimpleEvent(start: "20260925T100000", end: "20260925T110000",
                extra: "RRULE:FREQ=MONTHLY;BYDAY=-1FR;COUNT=3"),
            new DateTime(2026, 9, 1), new DateTime(2027, 1, 1));

        Assert.Equal(
            new[]
            {
                new DateTime(2026, 9, 25, 10, 0, 0),
                new DateTime(2026, 10, 30, 10, 0, 0),
                new DateTime(2026, 11, 27, 10, 0, 0),
            },
            starts);
    }

    [Fact]
    public void FREQ_YEARLYは毎年同じ日に発生する()
    {
        var starts = ExpandStarts(
            TestData.SimpleEvent(extra: "RRULE:FREQ=YEARLY;COUNT=3"),
            new DateTime(2026, 1, 1), new DateTime(2030, 1, 1));

        Assert.Equal(
            new[]
            {
                new DateTime(2026, 9, 10, 10, 0, 0),
                new DateTime(2027, 9, 10, 10, 0, 0),
                new DateTime(2028, 9, 10, 10, 0, 0),
            },
            starts);
    }

    [Fact]
    public void UNTILで終了日以降は発生しない()
    {
        var starts = ExpandStarts(
            TestData.SimpleEvent(extra: "RRULE:FREQ=DAILY;UNTIL=20260913T110000"),
            new DateTime(2026, 9, 1), new DateTime(2026, 10, 1));

        Assert.Equal(4, starts.Count);
        Assert.Equal(new DateTime(2026, 9, 13, 10, 0, 0), starts[^1]);
    }

    [Fact]
    public void EXDATEで指定回が除外される()
    {
        var starts = ExpandStarts(
            TestData.SimpleEvent(extra: "RRULE:FREQ=DAILY;COUNT=5\r\nEXDATE:20260912T100000"),
            new DateTime(2026, 9, 1), new DateTime(2026, 10, 1));

        Assert.Equal(4, starts.Count);
        Assert.DoesNotContain(new DateTime(2026, 9, 12, 10, 0, 0), starts);
    }

    [Fact]
    public void 複数のEXDATEをまとめて指定できる()
    {
        var starts = ExpandStarts(
            TestData.SimpleEvent(extra: "RRULE:FREQ=DAILY;COUNT=5\r\nEXDATE:20260911T100000,20260912T100000"),
            new DateTime(2026, 9, 1), new DateTime(2026, 10, 1));

        Assert.Equal(3, starts.Count);
    }

    [Fact]
    public void RECURRENCE_IDで特定回の時刻を変更できる()
    {
        var ics = TestData.Calendar(
            TestData.SimpleEvent(extra: "RRULE:FREQ=DAILY;COUNT=3"),
            "UID:event-001@example.local\r\n" +
            "RECURRENCE-ID:20260911T100000\r\n" +
            "DTSTART:20260911T150000\r\n" +
            "DTEND:20260911T160000\r\n" +
            "SUMMARY:時間変更\r\nSEQUENCE:1");

        var doc = IcsParser.Parse(ics);
        var group = SourceSnapshot.Build("src", doc.Events).Groups.Values.Single();
        var occurrences = RecurrenceExpander.Expand(
            group,
            new DateTimeOffset(new DateTime(2026, 9, 1), TimeSpan.FromHours(9)),
            new DateTimeOffset(new DateTime(2026, 10, 1), TimeSpan.FromHours(9)),
            Tz);

        Assert.Equal(3, occurrences.Count);
        var changed = occurrences.Single(o => o.Start.Date == new DateTime(2026, 9, 11));
        Assert.Equal(new DateTime(2026, 9, 11, 15, 0, 0), changed.Start.DateTime);
        Assert.Equal("時間変更", changed.Summary);
    }

    [Fact]
    public void RECURRENCE_IDでCANCELLEDにした回は表示されない()
    {
        var ics = TestData.Calendar(
            TestData.SimpleEvent(extra: "RRULE:FREQ=DAILY;COUNT=3"),
            "UID:event-001@example.local\r\n" +
            "RECURRENCE-ID:20260911T100000\r\n" +
            "DTSTART:20260911T100000\r\n" +
            "DTEND:20260911T110000\r\n" +
            "STATUS:CANCELLED\r\nSEQUENCE:1");

        var group = SourceSnapshot.Build("src", IcsParser.Parse(ics).Events).Groups.Values.Single();
        var occurrences = RecurrenceExpander.Expand(
            group,
            new DateTimeOffset(new DateTime(2026, 9, 1), TimeSpan.FromHours(9)),
            new DateTimeOffset(new DateTime(2026, 10, 1), TimeSpan.FromHours(9)),
            Tz);

        Assert.Equal(2, occurrences.Count);
        Assert.DoesNotContain(occurrences, o => o.Start.Date == new DateTime(2026, 9, 11));
    }

    [Fact]
    public void 終了のない繰り返しでも表示期間だけが展開される()
    {
        var starts = ExpandStarts(
            TestData.SimpleEvent(extra: "RRULE:FREQ=DAILY"),
            new DateTime(2026, 10, 1), new DateTime(2026, 11, 1));

        Assert.Equal(31, starts.Count);
        Assert.Equal(new DateTime(2026, 10, 1, 10, 0, 0), starts[0]);
        Assert.Equal(new DateTime(2026, 10, 31, 10, 0, 0), starts[^1]);
    }

    [Fact]
    public void 繰り返さない予定は1件だけ返る()
    {
        var starts = ExpandStarts(
            TestData.SimpleEvent(),
            new DateTime(2026, 9, 1), new DateTime(2026, 10, 1));

        Assert.Single(starts);
    }

    [Fact]
    public void 期間外の予定は返らない()
    {
        var starts = ExpandStarts(
            TestData.SimpleEvent(),
            new DateTime(2026, 10, 1), new DateTime(2026, 11, 1));

        Assert.Empty(starts);
    }

    [Fact]
    public void 期間をまたぐ予定も返る()
    {
        var starts = ExpandStarts(
            TestData.SimpleEvent(start: "20260930T230000", end: "20261001T020000"),
            new DateTime(2026, 10, 1), new DateTime(2026, 11, 1));

        Assert.Single(starts);
    }

    [Fact]
    public void BYSETPOSで月内の最終平日を選べる()
    {
        var starts = ExpandStarts(
            TestData.SimpleEvent(start: "20260930T100000", end: "20260930T110000",
                extra: "RRULE:FREQ=MONTHLY;BYDAY=MO,TU,WE,TH,FR;BYSETPOS=-1;COUNT=3"),
            new DateTime(2026, 9, 1), new DateTime(2027, 1, 1));

        Assert.Equal(
            new[]
            {
                new DateTime(2026, 9, 30, 10, 0, 0),
                new DateTime(2026, 10, 30, 10, 0, 0),
                new DateTime(2026, 11, 30, 10, 0, 0),
            },
            starts);
    }

    [Fact]
    public void 終日の繰り返し予定も展開される()
    {
        var starts = ExpandStarts(
            "UID:allday-rec@example.local\r\nDTSTART;VALUE=DATE:20260910\r\n" +
            "DTEND;VALUE=DATE:20260911\r\nSUMMARY:終日\r\nRRULE:FREQ=WEEKLY;COUNT=3",
            new DateTime(2026, 9, 1), new DateTime(2026, 10, 15));

        Assert.Equal(
            new[]
            {
                new DateTime(2026, 9, 10),
                new DateTime(2026, 9, 17),
                new DateTime(2026, 9, 24),
            },
            starts);
    }
}
