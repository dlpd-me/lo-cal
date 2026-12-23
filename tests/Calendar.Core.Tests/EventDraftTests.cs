using Calendar.Core.Ics;
using Calendar.Core.Models;
using Calendar.Core.Services;
using Xunit;

namespace Calendar.Core.Tests;

public class EventDraftTests
{
    private static readonly DateTime Now = new(2026, 11, 1, 3, 4, 5, 678, DateTimeKind.Utc);

    /// <summary>新規予定の既定の開始を決める、現在のローカル時刻。</summary>
    private static readonly DateTime LocalNow = new(2026, 11, 5, 14, 10, 30);

    private static CalendarEvent ParseOne(string body) =>
        IcsParser.Parse(TestData.Calendar(body), "src").Events.Single();

    [Fact]
    public void 新規の既定は次の正時から1時間()
    {
        var draft = EventDraft.ForNew("src", new DateOnly(2026, 11, 5), LocalNow);

        Assert.Equal(new DateTime(2026, 11, 5, 15, 0, 0), draft.Start);
        Assert.Equal(new DateTime(2026, 11, 5, 16, 0, 0), draft.End);
        Assert.True(draft.IsNew);
    }

    [Theory]
    // 今日
    [InlineData("2026-11-05", "2026-11-05T14:10:00", "2026-11-05T15:00:00")]
    [InlineData("2026-11-05", "2026-11-05T14:59:59", "2026-11-05T15:00:00")]
    [InlineData("2026-11-05", "2026-11-05T14:00:00", "2026-11-05T15:00:00")]
    [InlineData("2026-11-05", "2026-11-05T00:00:00", "2026-11-05T01:00:00")]
    [InlineData("2026-11-05", "2026-11-05T22:30:00", "2026-11-05T23:00:00")]
    // 今日の 23 時台は翌日の 0:00（月や年もまたぐ）
    [InlineData("2026-11-05", "2026-11-05T23:00:00", "2026-11-06T00:00:00")]
    [InlineData("2026-12-31", "2026-12-31T23:40:00", "2027-01-01T00:00:00")]
    // 今日以外の日は時刻だけを合わせ、日は動かさない
    [InlineData("2026-11-20", "2026-11-05T14:10:00", "2026-11-20T15:00:00")]
    [InlineData("2026-11-01", "2026-11-05T14:10:00", "2026-11-01T15:00:00")]
    [InlineData("2026-11-20", "2026-11-05T23:40:00", "2026-11-20T00:00:00")]
    public void 時刻の指定が無い新規の開始は現在時刻から決まる(string date, string now, string expected)
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;

        var start = EventDraft.DefaultStart(DateOnly.Parse(date, culture), DateTime.Parse(now, culture));

        Assert.Equal(DateTime.Parse(expected, culture), start);
    }

    [Fact]
    public void 深夜に追加した既定の予定は終了も翌日になる()
    {
        var draft = EventDraft.ForNew("src", new DateOnly(2026, 11, 5), new DateTime(2026, 11, 5, 23, 40, 0));

        Assert.Equal(new DateTime(2026, 11, 6, 0, 0, 0), draft.Start);
        Assert.Equal(new DateTime(2026, 11, 6, 1, 0, 0), draft.End);
    }

    [Fact]
    public void 終日の新規は現在時刻によらず指定日になる()
    {
        var draft = EventDraft.ForNew(
            "src", new DateOnly(2026, 11, 5), new DateTime(2026, 11, 5, 23, 40, 0), allDay: true);

        Assert.Equal(new DateTime(2026, 11, 5), draft.Start);
        Assert.Equal(new DateTime(2026, 11, 5), draft.End);
    }

    [Theory]
    [InlineData("2026-11-05", "2026-11-05T14:10:00")]
    [InlineData("2026-11-05", "2026-11-05T22:30:00")] // 23:00〜翌 0:00
    [InlineData("2026-11-05", "2026-11-05T23:30:00")] // 翌 0:00〜1:00
    [InlineData("2026-11-20", "2026-11-05T22:30:00")]
    [InlineData("2026-11-20", "2026-11-05T23:30:00")]
    public void 変えずに終日へ切り替えると選んだ日の1日になり外すと元へ戻る(string date, string now)
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        var selected = DateOnly.Parse(date, culture);
        var draft = EventDraft.ForNew("src", selected, DateTime.Parse(now, culture));

        var change = draft.SwitchToAllDay(draft.Start, draft.End);

        Assert.Equal((selected, selected), (change.First, change.Last));
        Assert.Equal((draft.Start, draft.End), change.Restore(change.First, change.Last));
    }

    [Fact]
    public void 時間帯23時から追加した予定も終日にすると1日になる()
    {
        var draft = EventDraft.ForNew("src", new DateOnly(2026, 11, 5), LocalNow, hour: 23);

        var change = draft.SwitchToAllDay(draft.Start, draft.End);

        Assert.Equal((new DateOnly(2026, 11, 5), new DateOnly(2026, 11, 5)), (change.First, change.Last));
    }

    [Fact]
    public void 開始日だけ変えてから終日にすると変えた日の1日になる()
    {
        var draft = EventDraft.ForNew("src", new DateOnly(2026, 11, 5), new DateTime(2026, 11, 5, 22, 30, 0));

        var change = draft.SwitchToAllDay(new DateTime(2026, 11, 10, 23, 0, 0), new DateTime(2026, 11, 11, 0, 0, 0));

        Assert.Equal((new DateOnly(2026, 11, 10), new DateOnly(2026, 11, 10)), (change.First, change.Last));
    }

    [Fact]
    public void 変えた日付範囲は終日にしても保つ()
    {
        var draft = EventDraft.ForNew("src", new DateOnly(2026, 11, 5), new DateTime(2026, 11, 5, 22, 30, 0));

        var change = draft.SwitchToAllDay(draft.Start, new DateTime(2026, 11, 7, 0, 0, 0));

        Assert.Equal((new DateOnly(2026, 11, 5), new DateOnly(2026, 11, 7)), (change.First, change.Last));
    }

    [Fact]
    public void 既存の予定は終日にしても開始と終了の日を保つ()
    {
        var original = ParseOne("UID:a@x\r\nDTSTART:20261105T230000\r\nDTEND:20261106T000000\r\nSUMMARY:x");
        var draft = EventDraft.FromEvent(original, TestData.TokyoResolver());

        var change = draft.SwitchToAllDay(draft.Start, draft.End);

        Assert.Equal((new DateOnly(2026, 11, 5), new DateOnly(2026, 11, 6)), (change.First, change.Last));
    }

    [Fact]
    public void 終日の間に日付を変えて外すとその日付に元の時刻が付く()
    {
        var draft = EventDraft.ForNew("src", new DateOnly(2026, 11, 5), new DateTime(2026, 11, 5, 22, 30, 0));
        var change = draft.SwitchToAllDay(draft.Start, draft.End);

        // 1 日だけなら、23:00〜0:00 が逆転しないよう終了を翌日にする。
        Assert.Equal(
            (new DateTime(2026, 11, 10, 23, 0, 0), new DateTime(2026, 11, 11, 0, 0, 0)),
            change.Restore(new DateOnly(2026, 11, 10), new DateOnly(2026, 11, 10)));
        Assert.Equal(
            (new DateTime(2026, 11, 10, 23, 0, 0), new DateTime(2026, 11, 12, 0, 0, 0)),
            change.Restore(new DateOnly(2026, 11, 10), new DateOnly(2026, 11, 12)));
    }

    [Theory]
    [InlineData("2026-11-05T23:30:00", "2026-11-06", "2026-11-06")] // 戻した時刻が最初の値（翌 0:00〜1:00）と同じになる
    [InlineData("2026-11-05T22:30:00", "2026-11-05", "2026-11-06")] // 戻した長さが既定（23:00〜翌 0:00）と同じになる
    [InlineData("2026-11-05T22:30:00", "2026-11-10", "2026-11-10")]
    [InlineData("2026-11-05T14:10:00", "2026-11-10", "2026-11-12")]
    public void 終日の間に変えた日付は外して再び終日にしても保つ(string now, string first, string last)
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        var dates = (First: DateOnly.Parse(first, culture), Last: DateOnly.Parse(last, culture));
        var draft = EventDraft.ForNew("src", new DateOnly(2026, 11, 5), DateTime.Parse(now, culture));

        var change = draft.SwitchToAllDay(draft.Start, draft.End);
        var (start, end) = draft.SwitchToTimed(change, dates.First, dates.Last);
        for (var i = 0; i < 2; i++)
        {
            change = draft.SwitchToAllDay(start, end);

            Assert.Equal(dates, (change.First, change.Last));
            Assert.Equal((start, end), draft.SwitchToTimed(change, change.First, change.Last));
        }
    }

    [Fact]
    public void 日付を変えなければ終日を何度切り替えても選んだ日のまま()
    {
        var selected = new DateOnly(2026, 11, 5);
        var draft = EventDraft.ForNew("src", selected, new DateTime(2026, 11, 5, 23, 30, 0));

        for (var i = 0; i < 3; i++)
        {
            var change = draft.SwitchToAllDay(draft.Start, draft.End);

            Assert.Equal((selected, selected), (change.First, change.Last));
            Assert.Equal((draft.Start, draft.End), draft.SwitchToTimed(change, change.First, change.Last));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // 一度終日を付けて外した後
    public void 開始を変えて最初の値へ戻してから終日にするとその日になる(bool toggledBefore)
    {
        var draft = EventDraft.ForNew("src", new DateOnly(2026, 11, 5), new DateTime(2026, 11, 5, 23, 30, 0));
        if (toggledBefore)
        {
            var before = draft.SwitchToAllDay(draft.Start, draft.End);
            draft.SwitchToTimed(before, before.First, before.Last);
        }

        draft.NoteTimedInput(draft.Start.AddDays(1), draft.End.AddDays(1));
        draft.NoteTimedInput(draft.Start, draft.End);
        var change = draft.SwitchToAllDay(draft.Start, draft.End);

        Assert.Equal((new DateOnly(2026, 11, 6), new DateOnly(2026, 11, 6)), (change.First, change.Last));
    }

    [Fact]
    public void 時刻を指定した新規はその時刻から始まる()
    {
        var draft = EventDraft.ForNew("src", new DateOnly(2026, 11, 5), LocalNow, hour: 14);

        Assert.Equal(new DateTime(2026, 11, 5, 14, 0, 0), draft.Start);
    }

    [Fact]
    public void 新規予定はUIDを採番しフローティング時刻で保存する()
    {
        var draft = EventDraft.ForNew("src", new DateOnly(2026, 11, 5), LocalNow, hour: 14);
        draft.Summary = "  打ち合わせ  ";

        var e = draft.ToEvent(TestData.TokyoResolver(), Now);

        Assert.EndsWith("@calendar.local", e.Uid);
        Assert.Equal("打ち合わせ", e.Summary);
        Assert.Equal(CalDateTimeKind.Floating, e.Start.Kind);
        Assert.Equal(new DateTime(2026, 11, 5, 14, 0, 0), e.Start.Value);
        Assert.Equal(new DateTime(2026, 11, 1, 3, 4, 5), e.LastModified!.Value.Value);
        Assert.Equal("src", e.SourceId);
    }

    [Fact]
    public void 終日予定の終了日はその日を含みDTENDは翌日になる()
    {
        var draft = EventDraft.ForNew("src", new DateOnly(2026, 11, 5), LocalNow, allDay: true);
        draft.Summary = "出張";
        draft.End = new DateTime(2026, 11, 7);

        var e = draft.ToEvent(TestData.TokyoResolver(), Now);

        Assert.True(e.IsAllDay);
        Assert.Equal(new DateTime(2026, 11, 5), e.Start.Value);
        Assert.Equal(new DateTime(2026, 11, 8), e.End.Value);
    }

    [Fact]
    public void 終日予定を読み込むと終了日は最終日になる()
    {
        var original = ParseOne("UID:a@x\r\nDTSTART;VALUE=DATE:20261105\r\nDTEND;VALUE=DATE:20261108\r\nSUMMARY:出張");

        var draft = EventDraft.FromEvent(original, TestData.TokyoResolver());

        Assert.True(draft.IsAllDay);
        Assert.Equal(new DateTime(2026, 11, 5), draft.Start);
        Assert.Equal(new DateTime(2026, 11, 7), draft.End);
    }

    [Fact]
    public void 件名が空なら保存できない()
    {
        var draft = EventDraft.ForNew("src", new DateOnly(2026, 11, 5), LocalNow);

        Assert.NotNull(draft.Validate());
        Assert.Throws<InvalidOperationException>(() => draft.ToEvent(TestData.TokyoResolver()));
    }

    [Fact]
    public void 終了が開始より前なら保存できない()
    {
        var draft = EventDraft.ForNew("src", new DateOnly(2026, 11, 5), LocalNow, hour: 10);
        draft.Summary = "x";
        draft.End = draft.Start.AddMinutes(-1);

        Assert.NotNull(draft.Validate());
    }

    [Fact]
    public void 修正はUIDと画面で扱わない項目を引き継ぎSEQUENCEを上げる()
    {
        var original = ParseOne(
            "UID:r@x\r\nDTSTART:20261102T090000\r\nDTEND:20261102T100000\r\nRRULE:FREQ=WEEKLY\r\n" +
            "EXDATE:20261109T090000\r\nCATEGORIES:会議\r\nSEQUENCE:3\r\nSUMMARY:定例");
        var draft = EventDraft.FromEvent(original, TestData.TokyoResolver());
        draft.Summary = "定例（変更）";

        var e = draft.ToEvent(TestData.TokyoResolver(), Now);

        Assert.True(draft.IsSeries);
        Assert.Equal("r@x", e.Uid);
        Assert.Equal("定例（変更）", e.Summary);
        Assert.Equal(4, e.Sequence);
        Assert.Equal(original.Rule!.Raw, e.Rule!.Raw);
        Assert.Single(e.ExDates);
        Assert.Equal(new[] { "会議" }, e.Categories);
    }

    [Fact]
    public void 時刻を変えなければ元のUTC表現を保つ()
    {
        var original = ParseOne("UID:u@x\r\nDTSTART:20261105T010000Z\r\nDTEND:20261105T020000Z\r\nSUMMARY:UTC");
        var draft = EventDraft.FromEvent(original, TestData.TokyoResolver());
        Assert.Equal(new DateTime(2026, 11, 5, 10, 0, 0), draft.Start);

        draft.End = new DateTime(2026, 11, 5, 12, 0, 0);
        var e = draft.ToEvent(TestData.TokyoResolver(), Now);

        Assert.Equal(original.Start, e.Start);
        Assert.Equal(CalDateTimeKind.Utc, e.End.Kind);
        Assert.Equal(new DateTime(2026, 11, 5, 3, 0, 0), e.End.Value);
    }

    [Fact]
    public void 例外回の修正はRECURRENCE_IDを保つ()
    {
        var original = ParseOne(
            "UID:r@x\r\nRECURRENCE-ID:20261103T090000\r\nDTSTART:20261103T150000\r\nDTEND:20261103T160000\r\nSUMMARY:例外");
        var draft = EventDraft.FromEvent(original, TestData.TokyoResolver());
        draft.Summary = "例外（変更）";

        var e = draft.ToEvent(TestData.TokyoResolver(), Now);

        Assert.False(draft.IsSeries);
        Assert.Equal(original.RecurrenceId, e.RecurrenceId);
    }
}

[Collection(FileWatchCollection.Name)]
public class EventEditingServiceTests
{
    private static readonly DateTime LocalNow = new(2026, 11, 5, 14, 10, 30);

    private static CalendarService CreateService(TempDirectory dir) =>
        new(new SettingsStore(dir.Path), new CalendarStore(TestData.TokyoResolver()));

    [Fact]
    public async Task 追加した予定を修正できる()
    {
        using var dir = new TempDirectory();
        using var service = CreateService(dir);
        await service.InitializeAsync();
        var calendar = await service.AddCalendarAsync("個人用");

        var draft = EventDraft.ForNew(calendar.Id, new DateOnly(2026, 11, 5), LocalNow);
        draft.Summary = "初回";
        var added = await service.SaveEventAsync(draft);

        var edit = EventDraft.FromEvent(Assert.Single(service.GetEvents(calendar.Id)), service.Store.TimeZones);
        edit.Summary = "修正後";
        edit.Location = "会議室";
        await service.SaveEventAsync(edit);

        var e = Assert.Single(service.GetEvents(calendar.Id));
        Assert.Equal(added.Uid, e.Uid);
        Assert.Equal("修正後", e.Summary);
        Assert.Equal("会議室", e.Location);
    }

    [Fact]
    public async Task 購読予定を修正しても同じ内容の購読ファイルでは戻らない()
    {
        using var dir = new TempDirectory();
        dir.WriteAtomic("watched.ics", TestData.Calendar(TestData.SimpleEvent(summary: "購読元")));
        using var service = CreateService(dir);
        await service.InitializeAsync();
        var calendar = await service.AddCalendarAsync("購読", dir.File("watched.ics"));

        var edit = EventDraft.FromEvent(Assert.Single(service.GetEvents(calendar.Id)), service.Store.TimeZones);
        edit.Summary = "手動で修正";
        await service.SaveEventAsync(edit);
        await service.ImportFromSubscriptionAsync(calendar.Id, force: true);

        Assert.Equal("手動で修正", Assert.Single(service.GetEvents(calendar.Id)).Summary);
    }

    [Fact]
    public async Task 修正ではカレンダーを移せない()
    {
        using var dir = new TempDirectory();
        using var service = CreateService(dir);
        await service.InitializeAsync();
        var a = await service.AddCalendarAsync("A");
        var b = await service.AddCalendarAsync("B");
        var draft = EventDraft.ForNew(a.Id, new DateOnly(2026, 11, 5), LocalNow);
        draft.Summary = "x";
        await service.SaveEventAsync(draft);

        var edit = EventDraft.FromEvent(Assert.Single(service.GetEvents(a.Id)), service.Store.TimeZones);
        edit.SourceId = b.Id;

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveEventAsync(edit));
    }
}
