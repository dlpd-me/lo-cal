using Calendar.Core.Ics;
using Calendar.Core.Models;
using Calendar.Core.Services;
using Xunit;

namespace Calendar.Core.Tests;

public class EventDraftTests
{
    private static readonly DateTime Now = new(2026, 11, 1, 3, 4, 5, 678, DateTimeKind.Utc);

    private static CalendarEvent ParseOne(string body) =>
        IcsParser.Parse(TestData.Calendar(body), "src").Events.Single();

    [Fact]
    public void 新規の既定は指定日の9時から1時間()
    {
        var draft = EventDraft.ForNew("src", new DateOnly(2026, 11, 5));

        Assert.Equal(new DateTime(2026, 11, 5, 9, 0, 0), draft.Start);
        Assert.Equal(new DateTime(2026, 11, 5, 10, 0, 0), draft.End);
        Assert.True(draft.IsNew);
    }

    [Fact]
    public void 時刻を指定した新規はその時刻から始まる()
    {
        var draft = EventDraft.ForNew("src", new DateOnly(2026, 11, 5), hour: 14);

        Assert.Equal(new DateTime(2026, 11, 5, 14, 0, 0), draft.Start);
    }

    [Fact]
    public void 新規予定はUIDを採番しフローティング時刻で保存する()
    {
        var draft = EventDraft.ForNew("src", new DateOnly(2026, 11, 5), hour: 14);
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
        var draft = EventDraft.ForNew("src", new DateOnly(2026, 11, 5), allDay: true);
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
        var draft = EventDraft.ForNew("src", new DateOnly(2026, 11, 5));

        Assert.NotNull(draft.Validate());
        Assert.Throws<InvalidOperationException>(() => draft.ToEvent(TestData.TokyoResolver()));
    }

    [Fact]
    public void 終了が開始より前なら保存できない()
    {
        var draft = EventDraft.ForNew("src", new DateOnly(2026, 11, 5), hour: 10);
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
    private static CalendarService CreateService(TempDirectory dir) =>
        new(new SettingsStore(dir.Path), new CalendarStore(TestData.TokyoResolver()));

    [Fact]
    public async Task 追加した予定を修正できる()
    {
        using var dir = new TempDirectory();
        using var service = CreateService(dir);
        await service.InitializeAsync();
        var calendar = await service.AddCalendarAsync("個人用");

        var draft = EventDraft.ForNew(calendar.Id, new DateOnly(2026, 11, 5));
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
        var draft = EventDraft.ForNew(a.Id, new DateOnly(2026, 11, 5));
        draft.Summary = "x";
        await service.SaveEventAsync(draft);

        var edit = EventDraft.FromEvent(Assert.Single(service.GetEvents(a.Id)), service.Store.TimeZones);
        edit.SourceId = b.Id;

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveEventAsync(edit));
    }
}
