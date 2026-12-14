using Calendar.Core.Models;
using Calendar.Core.Services;
using Xunit;

namespace Calendar.Core.Tests;

[Collection(FileWatchCollection.Name)]
public class MiniCalendarTests
{
    private static readonly DateOnly Today = new(2026, 11, 10);

    private static CalendarService CreateService(TempDirectory dir) =>
        new(new SettingsStore(dir.Path), new CalendarStore(TestData.TokyoResolver()));

    private static async Task<CalendarService> PrepareAsync(TempDirectory dir)
    {
        var service = CreateService(dir);
        await service.InitializeAsync();

        var work = await service.AddCalendarAsync("仕事");
        await service.UpsertEventsAsync(work.Id, new[]
        {
            Timed("nov@x", new DateTime(2026, 11, 12, 10, 0, 0), "11月の予定"),
            Timed("dec@x", new DateTime(2026, 12, 3, 10, 0, 0), "12月の予定"),
            Timed("oct-edge@x", new DateTime(2026, 10, 31, 10, 0, 0), "前月末の予定"),
            Timed("today-pm@x", new DateTime(2026, 11, 10, 15, 0, 0), "今日の午後"),
            Timed("today-am@x", new DateTime(2026, 11, 10, 9, 0, 0), "今日の午前"),
        });

        var holiday = await service.AddCalendarAsync("祝日", isHolidayCalendar: true);
        await service.UpsertEventsAsync(holiday.Id, new[]
        {
            AllDay("h1@x", new DateTime(2026, 11, 3), "文化の日"),
            AllDay("h2@x", new DateTime(2026, 11, 23), "勤労感謝の日"),
            AllDay("h3@x", new DateTime(2026, 12, 31), "大みそか"),
            AllDay("h4@x", new DateTime(2026, 11, 10), "記念日"),
        });
        return service;
    }

    private static CalendarEvent Timed(string uid, DateTime start, string summary) => new()
    {
        Uid = uid,
        Summary = summary,
        Start = CalDateTime.FromFloating(start),
        End = CalDateTime.FromFloating(start.AddHours(1)),
    };

    private static CalendarEvent AllDay(string uid, DateTime date, string summary) => new()
    {
        Uid = uid,
        Summary = summary,
        Start = CalDateTime.FromDate(date),
        End = CalDateTime.FromDate(date.AddDays(1)),
    };

    [Fact]
    public async Task 今月は予定と祝日を載せる()
    {
        using var dir = new TempDirectory();
        using var service = await PrepareAsync(dir);

        var month = MiniCalendarMonth.Build(service, Today);

        Assert.True(month.IncludesEvents);
        Assert.Equal(new DateOnly(2026, 11, 1), month.Month);
        Assert.Equal("11月の予定", Assert.Single(month.Events[new DateOnly(2026, 11, 12)]).Summary);
        Assert.Equal("文化の日", month.Holidays[new DateOnly(2026, 11, 3)]);
        // 祝日カレンダーの予定は予定としては載せない。
        Assert.False(month.Events.ContainsKey(new DateOnly(2026, 11, 3)));
    }

    [Fact]
    public async Task 今月でも前後の月のセルには予定を載せない()
    {
        using var dir = new TempDirectory();
        using var service = await PrepareAsync(dir);

        var month = MiniCalendarMonth.Build(service, Today);

        // 2026/11 のグリッドは 11/1(日) 始まり。10/31 はグリッド外、12/3 ははみ出しセル。
        Assert.False(month.Events.ContainsKey(new DateOnly(2026, 12, 3)));
        Assert.False(month.Events.ContainsKey(new DateOnly(2026, 10, 31)));
    }

    [Fact]
    public async Task ほかの月は祝日だけを載せる()
    {
        using var dir = new TempDirectory();
        using var service = await PrepareAsync(dir);

        var month = MiniCalendarMonth.Build(service, Today, monthOffset: 1);

        Assert.False(month.IncludesEvents);
        Assert.Equal(new DateOnly(2026, 12, 1), month.Month);
        Assert.Empty(month.Events);
        Assert.Equal("大みそか", month.Holidays[new DateOnly(2026, 12, 31)]);
    }

    [Fact]
    public async Task グリッドは日曜始まりで月の週数に合わせる()
    {
        using var dir = new TempDirectory();
        using var service = await PrepareAsync(dir);

        var may = MiniCalendarMonth.Build(service, Today, monthOffset: -6);

        Assert.Equal(new DateOnly(2026, 5, 1), may.Month);
        Assert.Equal(DayOfWeek.Sunday, may.GridStart.DayOfWeek);
        Assert.Equal(6, may.Weeks);
    }

    [Fact]
    public async Task 非表示のカレンダーは載せない()
    {
        using var dir = new TempDirectory();
        using var service = await PrepareAsync(dir);
        service.SetVisibility(service.Sources.First(s => s.Name == "仕事").Id, false);

        var month = MiniCalendarMonth.Build(service, Today);

        Assert.Empty(month.Events);
    }

    [Fact]
    public async Task 今日の予定は開始順に並び祝日も分かる()
    {
        using var dir = new TempDirectory();
        using var service = await PrepareAsync(dir);

        var month = MiniCalendarMonth.Build(service, Today);

        Assert.Equal(new[] { "今日の午前", "今日の午後" }, month.TodayEvents.Select(o => o.Summary));
        Assert.Equal("記念日", month.TodayHoliday);
    }

    [Fact]
    public async Task ほかの月を表示していても今日の予定は載せる()
    {
        using var dir = new TempDirectory();
        using var service = await PrepareAsync(dir);

        var month = MiniCalendarMonth.Build(service, Today, monthOffset: 2);

        Assert.Empty(month.Events);
        Assert.Equal(2, month.TodayEvents.Count);
    }

    [Fact]
    public void 既定では通知領域に常駐し設定は引き継がれる()
    {
        using var dir = new TempDirectory();
        using (var service = CreateService(dir))
        {
            service.LoadSettings();
            Assert.True(service.ResideInTray);
            service.ResideInTray = false;
        }

        using var reopened = CreateService(dir);
        reopened.LoadSettings();
        Assert.False(reopened.ResideInTray);
    }
}
