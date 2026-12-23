using Calendar.Core.Ics;
using Calendar.Core.Models;
using Calendar.Core.Services;
using Xunit;

namespace Calendar.Core.Tests;

/// <summary>予定の通知。VALARM の読み書き、鳴らす時刻、止まっていた間の扱い、入力欄の選択肢。</summary>
public class AlarmTests
{
    private const string Id = "src";
    private static readonly DateTime LocalNow = new(2026, 9, 10, 8, 0, 0);

    private static readonly AlarmDefaults Defaults = new(
        new[] { EventAlarm.Before(15) }, new[] { EventAlarm.AllDay(previousDay: true, TimeSpan.FromHours(9)) });

    private static string Alarm(string trigger, string action = "DISPLAY") =>
        $"BEGIN:VALARM\r\nACTION:{action}\r\nDESCRIPTION:通知の説明\r\nTRIGGER{trigger}\r\nEND:VALARM";

    private static CalendarEvent ParseOne(string body) =>
        IcsParser.Parse(TestData.Calendar(body), Id).Events.Single();

    private static DateTimeOffset Jst(int month, int day, int hour, int minute = 0, int second = 0) =>
        new(2026, month, day, hour, minute, second, TimeSpan.FromHours(9));

    private static IReadOnlyList<AlarmNotice> Between(
        string body, DateTimeOffset after, DateTimeOffset until, CalendarSource? source = null, TimeZoneInfo? zone = null)
    {
        var store = new CalendarStore(new TimeZoneResolver(zone ?? TestData.Tokyo));
        Load(store, body);
        return AlarmPlanner.Between(
            store, new[] { source ?? new CalendarSource { Id = Id, Name = "x", Path = "x" } }, Defaults, after, until);
    }

    private static void Load(CalendarStore store, params string[] bodies) =>
        store.Update(SourceSnapshot.Build(Id, IcsParser.Parse(TestData.Calendar(bodies), Id).Events));

    // ------------------------------------------------------------ VALARM の読み書き

    [Theory]
    [InlineData(":-PT15M", -15, false)]
    [InlineData(":PT0S", 0, false)]
    [InlineData(":-P1D", -1440, false)]
    [InlineData(":-P1W", -10080, false)]
    [InlineData(":-P1DT2H30M", -1590, false)]
    [InlineData(";RELATED=END:-PT5M", -5, true)]
    [InlineData(";VALUE=DURATION:-PT10M", -10, false)]
    public void 相対のTRIGGERを読み書きできる(string trigger, int minutes, bool fromEnd)
    {
        var e = ParseOne(TestData.SimpleEvent(extra: Alarm(trigger)));

        Assert.Equal(new[] { new EventAlarm(TimeSpan.FromMinutes(minutes), fromEnd) }, e.Alarms);
        Assert.False(e.AlarmsEdited);
        var again = IcsParser.Parse(IcsWriter.Write(new[] { e }), Id).Events.Single();
        Assert.Equal(e.Alarms, again.Alarms);
        Assert.False(again.AlarmsEdited);
    }

    [Fact]
    public void 日時のTRIGGERを読み書きできる()
    {
        var e = ParseOne(TestData.SimpleEvent(extra: Alarm(";VALUE=DATE-TIME:20260910T003000Z")));

        Assert.Equal(new DateTime(2026, 9, 10, 0, 30, 0), Assert.Single(e.Alarms).At!.Value.Value);
        Assert.Equal(e.Alarms, IcsParser.Parse(IcsWriter.Write(new[] { e }), Id).Events.Single().Alarms);
    }

    [Fact]
    public void 通知の説明は予定のメモに混ざらない()
    {
        var e = ParseOne(TestData.SimpleEvent(extra: "DESCRIPTION:予定のメモ\r\n" + Alarm(":-PT15M")));

        Assert.Equal("予定のメモ", e.Description);
    }

    [Fact]
    public void メールの通知と同じ時刻の重複は取り込まない()
    {
        var e = ParseOne(TestData.SimpleEvent(
            extra: string.Join("\r\n", Alarm(":-PT30M", "EMAIL"), Alarm(":-PT15M"), Alarm(":-PT15M", "AUDIO"))));

        Assert.Equal(new[] { EventAlarm.Before(15) }, e.Alarms);
    }

    [Fact]
    public void 解釈できないTRIGGERは警告にして予定は残す()
    {
        var document = IcsParser.Parse(TestData.Calendar(TestData.SimpleEvent(extra: Alarm(":abc"))), Id);

        Assert.Empty(Assert.Single(document.Events).Alarms);
        Assert.NotEmpty(document.Warnings);
    }

    [Fact]
    public void 通知だけの変更も差分として知らせる()
    {
        var store = new CalendarStore(TestData.TokyoResolver());
        Load(store, TestData.SimpleEvent());
        var changed = 0;
        store.Changed += (_, _) => changed++;

        Load(store, TestData.SimpleEvent(extra: Alarm(":-PT15M")));

        Assert.Equal(1, changed);
    }

    // -------------------------------------------------------------- どの通知が効くか

    [Theory]
    [InlineData(true, false, 1)]
    [InlineData(false, false, 0)]
    [InlineData(false, true, 0)]
    public void 取り込んだ通知はカレンダーの設定がオンのときだけ鳴る(bool ring, bool applyDefault, int count)
    {
        var source = new CalendarSource
        {
            Id = Id, Name = "x", Path = "x", RingImportedAlarms = ring, ApplyDefaultAlarms = applyDefault,
        };
        var e = ParseOne(TestData.SimpleEvent(extra: Alarm(":-PT5M")));

        Assert.Equal(count, AlarmPlanner.Effective(e, source, Defaults).Count);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public void 通知の無い取り込みには設定がオンのときだけ既定を使う(bool applyDefault, int count)
    {
        var source = new CalendarSource { Id = Id, Name = "x", Path = "x", ApplyDefaultAlarms = applyDefault };

        Assert.Equal(count, AlarmPlanner.Effective(ParseOne(TestData.SimpleEvent()), source, Defaults).Count);
    }

    [Fact]
    public void アプリで通知なしにした予定には既定を使わない()
    {
        var source = new CalendarSource { Id = Id, Name = "x", Path = "x", ApplyDefaultAlarms = true };
        var draft = EventDraft.FromEvent(
            ParseOne(TestData.SimpleEvent()), TestData.TokyoResolver(), Defaults.Timed, Defaults);
        draft.TimedAlarms = Array.Empty<EventAlarm>();

        // 「通知なし」と決めたことが、マスタに書いて読み直しても残る。
        var saved = IcsParser.Parse(IcsWriter.Write(new[] { draft.ToEvent(TestData.TokyoResolver()) }), Id).Events.Single();

        Assert.True(saved.AlarmsEdited);
        Assert.Empty(AlarmPlanner.Effective(saved, source, Defaults));
    }

    // ---------------------------------------------------------------- 鳴らす時刻

    [Fact]
    public void 開始の15分前に鳴る()
    {
        var notice = Assert.Single(Between(
            TestData.SimpleEvent(extra: Alarm(":-PT15M")), Jst(9, 10, 0), Jst(9, 11, 0)));

        Assert.Equal(Jst(9, 10, 9, 45), notice.FireAt);
    }

    [Fact]
    public void 範囲は始まりを含まず終わりを含む()
    {
        var body = TestData.SimpleEvent(extra: Alarm(":-PT15M"));

        Assert.Empty(Between(body, Jst(9, 10, 9, 45), Jst(9, 10, 12)));
        Assert.Single(Between(body, Jst(9, 10, 9), Jst(9, 10, 9, 45)));
    }

    [Fact]
    public void 終わりを基準にした通知は終了から数える()
    {
        var notice = Assert.Single(Between(
            TestData.SimpleEvent(extra: Alarm(";RELATED=END:-PT5M")), Jst(9, 10, 0), Jst(9, 11, 0)));

        Assert.Equal(Jst(9, 10, 10, 55), notice.FireAt);
    }

    [Fact]
    public void 繰り返しは各回で鳴り除外日と例外回に従う()
    {
        var master = TestData.SimpleEvent(
            extra: "RRULE:FREQ=DAILY;COUNT=4\r\nEXDATE:20260911T100000\r\n" + Alarm(":-PT15M"));
        var moved = TestData.SimpleEvent(
            start: "20260912T150000", end: "20260912T160000",
            extra: "RECURRENCE-ID:20260912T100000\r\n" + Alarm(":-PT30M"));
        var store = new CalendarStore(TestData.TokyoResolver());
        Load(store, master, moved);

        var fired = AlarmPlanner.Between(
            store, new[] { new CalendarSource { Id = Id, Name = "x", Path = "x" } }, Defaults, Jst(9, 9, 0), Jst(9, 30, 0));

        Assert.Equal(new[] { Jst(9, 10, 9, 45), Jst(9, 12, 14, 30), Jst(9, 13, 9, 45) }, fired.Select(n => n.FireAt));
    }

    [Fact]
    public void 取り消した予定は鳴らない()
    {
        Assert.Empty(Between(
            TestData.SimpleEvent(extra: "STATUS:CANCELLED\r\n" + Alarm(":-PT15M")), Jst(9, 9, 0), Jst(9, 11, 0)));
    }

    [Fact]
    public void 終日の前日9時と当日9時に鳴る()
    {
        const string body = "UID:a@x\r\nDTSTART;VALUE=DATE:20260910\r\nDTEND;VALUE=DATE:20260911\r\nSUMMARY:出張\r\n";

        Assert.Equal(Jst(9, 9, 9), Assert.Single(Between(body + Alarm(":-PT15H"), Jst(9, 1, 0), Jst(9, 30, 0))).FireAt);
        Assert.Equal(Jst(9, 10, 9), Assert.Single(Between(body + Alarm(":PT9H"), Jst(9, 1, 0), Jst(9, 30, 0))).FireAt);
    }

    [Fact]
    public void 終日の通知は夏時間に切り替わる日も壁時計の時刻で鳴る()
    {
        // ニューヨークは 2026-03-08 の 2:00 に夏時間へ切り替わる。
        const string body = "UID:a@x\r\nDTSTART;VALUE=DATE:20260308\r\nDTEND;VALUE=DATE:20260309\r\nSUMMARY:x\r\n";

        var notice = Assert.Single(Between(
            body + Alarm(":PT9H"), Jst(3, 1, 0), Jst(3, 30, 0), zone: TestData.NewYork));

        Assert.Equal(new DateTimeOffset(2026, 3, 8, 9, 0, 0, TimeSpan.FromHours(-4)), notice.FireAt);
    }

    [Fact]
    public void 日時を指定した通知は繰り返しでも1度だけ鳴る()
    {
        var fired = Between(
            TestData.SimpleEvent(extra: "RRULE:FREQ=DAILY;COUNT=3\r\n" + Alarm(";VALUE=DATE-TIME:20260910T003000Z")),
            Jst(9, 1, 0), Jst(9, 30, 0));

        Assert.Equal(Jst(9, 10, 9, 30), Assert.Single(fired).FireAt);
    }

    // ------------------------------------------------------ 時刻の見張りと、止まっていた間

    private sealed class Clock(DateTimeOffset now)
    {
        public DateTimeOffset Now { get; set; } = now;
    }

    private static async Task<CalendarService> ServiceAsync(TempDirectory dir, params string[] bodies)
    {
        dir.WriteAtomic("feed.ics", TestData.Calendar(bodies));
        var service = new CalendarService(new SettingsStore(dir.Path), new CalendarStore(TestData.TokyoResolver()));
        service.LoadSettings();
        await service.AddCalendarAsync("仕事", dir.File("feed.ics"));
        return service;
    }

    [Fact]
    public async Task 時刻が来たら1度だけ鳴らし次の時刻を知らせる()
    {
        using var dir = new TempDirectory();
        using var service = await ServiceAsync(dir, TestData.SimpleEvent(extra: Alarm(":-PT15M")));
        var clock = new Clock(Jst(9, 10, 9));
        var scheduler = new AlarmScheduler(service, () => clock.Now);

        Assert.Empty(scheduler.Check());
        Assert.Equal(Jst(9, 10, 9, 45), scheduler.Next);

        clock.Now = Jst(9, 10, 9, 45);
        Assert.Single(scheduler.Check());
        Assert.Empty(scheduler.Check());
        Assert.Null(scheduler.Next);
    }

    [Theory]
    [InlineData(10, 30, 1)] // まだ終わっていない
    [InlineData(11, 0, 0)] // 終わった
    public async Task 止まっていた間の通知は終わっていない予定だけ次の起動で鳴らす(int hour, int minute, int count)
    {
        using var dir = new TempDirectory();
        using var service = await ServiceAsync(dir, TestData.SimpleEvent(extra: Alarm(":-PT15M")));
        var clock = new Clock(Jst(9, 10, 8));
        var first = new AlarmScheduler(service, () => clock.Now);
        first.Check();
        first.Stop();

        clock.Now = Jst(9, 10, hour, minute);
        Assert.Equal(count, new AlarmScheduler(service, () => clock.Now).Check().Count);

        // さらに次の起動では繰り返さない。
        Assert.Empty(new AlarmScheduler(service, () => clock.Now).Check());
    }

    [Fact]
    public async Task 初めての起動では過ぎた通知を鳴らさない()
    {
        using var dir = new TempDirectory();
        using var service = await ServiceAsync(dir, TestData.SimpleEvent(extra: Alarm(":-PT15M")));

        Assert.Empty(new AlarmScheduler(service, () => Jst(9, 10, 10, 30)).Check());
        Assert.Equal(Jst(9, 10, 10, 30), service.LastAlarmCheck);
    }

    [Fact]
    public async Task 鳴らす通知が無くても確かめた時刻を1時間ごとに記録する()
    {
        using var dir = new TempDirectory();
        using var service = await ServiceAsync(dir);
        var clock = new Clock(Jst(9, 10, 8));
        var scheduler = new AlarmScheduler(service, () => clock.Now);

        clock.Now = Jst(9, 10, 8, 59);
        scheduler.Check();
        Assert.Equal(Jst(9, 10, 8), service.LastAlarmCheck);

        clock.Now = Jst(9, 10, 9);
        scheduler.Check();
        Assert.Equal(Jst(9, 10, 9), service.LastAlarmCheck);
    }

    [Fact]
    public async Task 長さ0の予定の開始時刻の通知も鳴る()
    {
        using var dir = new TempDirectory();
        using var service = await ServiceAsync(
            dir, TestData.SimpleEvent(end: "20260910T100000", extra: Alarm(":PT0S")));
        var clock = new Clock(Jst(9, 10, 9, 59));
        var scheduler = new AlarmScheduler(service, () => clock.Now);
        scheduler.Check();

        clock.Now = Jst(9, 10, 10, 0, 20);
        Assert.Single(scheduler.Check());
    }

    [Fact]
    public async Task 時計を戻しても出していない通知はその時刻に鳴る()
    {
        using var dir = new TempDirectory();
        using var service = await ServiceAsync(dir, TestData.SimpleEvent(extra: Alarm(":-PT15M")));
        var clock = new Clock(Jst(9, 10, 12));
        var scheduler = new AlarmScheduler(service, () => clock.Now);
        scheduler.Check();

        clock.Now = Jst(9, 10, 9);
        Assert.Empty(scheduler.Check());
        Assert.Equal(Jst(9, 10, 9, 45), scheduler.Next);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // 時計を戻したまま起動し直す
    public async Task 時計を戻して同じ時刻を通っても出した通知を繰り返さず後の通知は鳴る(bool restart)
    {
        using var dir = new TempDirectory();
        var service = await ServiceAsync(
            dir, TestData.SimpleEvent(extra: Alarm(":-PT15M") + "\r\n" + Alarm(":-PT5M")));
        try
        {
            var clock = new Clock(Jst(9, 10, 9, 44));
            var scheduler = new AlarmScheduler(service, () => clock.Now);
            Assert.Empty(scheduler.Check());

            clock.Now = Jst(9, 10, 9, 45);
            Assert.Equal(Jst(9, 10, 9, 45), Assert.Single(scheduler.Check()).FireAt);

            clock.Now = Jst(9, 10, 9, 44);
            if (restart)
            {
                scheduler.Stop();
                service.Dispose();
                service = new CalendarService(new SettingsStore(dir.Path), new CalendarStore(TestData.TokyoResolver()));
                service.LoadSettings();
                await service.InitializeAsync();
                scheduler = new AlarmScheduler(service, () => clock.Now);
            }

            Assert.Empty(scheduler.Check());
            Assert.Equal(Jst(9, 10, 9, 55), scheduler.Next);

            clock.Now = Jst(9, 10, 9, 45);
            Assert.Empty(scheduler.Check());

            clock.Now = Jst(9, 10, 9, 55);
            Assert.Equal(Jst(9, 10, 9, 55), Assert.Single(scheduler.Check()).FireAt);
        }
        finally
        {
            service.Dispose();
        }
    }

    [Fact]
    public async Task 時計を戻しても繰り返し予定の別の回の通知は鳴る()
    {
        using var dir = new TempDirectory();
        using var service = await ServiceAsync(
            dir, TestData.SimpleEvent(extra: "RRULE:FREQ=DAILY;COUNT=2\r\n" + Alarm(":-PT15M")));
        var clock = new Clock(Jst(9, 10, 9, 44));
        var scheduler = new AlarmScheduler(service, () => clock.Now);
        scheduler.Check();
        clock.Now = Jst(9, 10, 9, 45);
        Assert.Single(scheduler.Check());

        clock.Now = Jst(9, 10, 9, 44);
        Assert.Empty(scheduler.Check());
        clock.Now = Jst(9, 11, 9, 45);
        Assert.Equal(Jst(9, 11, 9, 45), Assert.Single(scheduler.Check()).FireAt);
    }

    [Fact]
    public async Task 非表示のカレンダーと通知オフの間は鳴らない()
    {
        using var dir = new TempDirectory();
        using var service = await ServiceAsync(dir, TestData.SimpleEvent(extra: Alarm(":-PT15M")));
        var id = service.Sources.Single().Id;
        var clock = new Clock(Jst(9, 10, 9));
        var scheduler = new AlarmScheduler(service, () => clock.Now);

        service.SetVisibility(id, false);
        scheduler.Check();
        Assert.Null(scheduler.Next);

        service.SetVisibility(id, true);
        scheduler.Check();
        Assert.NotNull(scheduler.Next);

        service.NotificationsEnabled = false;
        clock.Now = Jst(9, 10, 9, 50);
        Assert.Empty(scheduler.Check());

        // オフの間に過ぎた通知は、オンに戻しても鳴らさない。
        service.NotificationsEnabled = true;
        Assert.Empty(scheduler.Check());
    }

    [Fact]
    public async Task 予定を追加したら次の確認で反映する()
    {
        using var dir = new TempDirectory();
        using var service = await ServiceAsync(dir);
        var scheduler = new AlarmScheduler(service, () => Jst(9, 10, 9));
        scheduler.Check();
        Assert.Null(scheduler.Next);

        var draft = EventDraft.ForNew(service.Sources.Single().Id, new DateOnly(2026, 9, 10), LocalNow, 14, defaults: Defaults);
        draft.Summary = "打ち合わせ";
        await service.SaveEventAsync(draft);

        scheduler.Check();
        Assert.Equal(Jst(9, 10, 13, 45), scheduler.Next);
    }

    [Theory]
    [InlineData(14, 0, 13, 45, false)] // 鳴らす時刻もこれから
    [InlineData(12, 10, 12, 0, true)] // 鳴らす時刻（11:55）はもう過ぎている
    [InlineData(12, 15, 12, 0, true)] // 鳴らす時刻がちょうど今
    public async Task 過ぎた予定の開始をこれからの時刻に変えたら鳴る(int hour, int minute, int fireHour, int fireMinute, bool now)
    {
        using var dir = new TempDirectory();
        using var service = await ServiceAsync(dir, TestData.SimpleEvent(extra: Alarm(":-PT15M")));
        var clock = new Clock(Jst(9, 10, 9));
        var scheduler = new AlarmScheduler(service, () => clock.Now);
        scheduler.Check();
        clock.Now = Jst(9, 10, 9, 45);
        Assert.Single(scheduler.Check());

        clock.Now = Jst(9, 10, 12);
        scheduler.Check();
        await MoveAsync(service, Jst(9, 10, hour, minute));

        var notices = scheduler.Check();
        if (!now)
        {
            Assert.Empty(notices);
            Assert.Equal(Jst(9, 10, fireHour, fireMinute), scheduler.Next);
            clock.Now = Jst(9, 10, fireHour, fireMinute);
            notices = scheduler.Check();
        }

        Assert.Equal(Jst(9, 10, hour, minute), Assert.Single(notices).Occurrence.Start);
        Assert.Empty(scheduler.Check());
    }

    [Fact]
    public async Task 開始を変えて過ぎた通知が2つあっても1度だけ鳴り先の通知はその時刻に鳴る()
    {
        using var dir = new TempDirectory();
        using var service = await ServiceAsync(dir, TestData.SimpleEvent(
            extra: string.Join("\r\n", Alarm(":-PT60M"), Alarm(":-PT30M"), Alarm(":-PT5M"))));
        var clock = new Clock(Jst(9, 10, 12));
        var scheduler = new AlarmScheduler(service, () => clock.Now);
        scheduler.Check();

        await MoveAsync(service, Jst(9, 10, 12, 10));

        Assert.Equal(Jst(9, 10, 11, 40), Assert.Single(scheduler.Check()).FireAt);
        Assert.Equal(Jst(9, 10, 12, 5), scheduler.Next);
        clock.Now = Jst(9, 10, 12, 5);
        Assert.Single(scheduler.Check());
    }

    [Fact]
    public async Task 繰り返しの開始を変えたら次の回の過ぎた通知だけが鳴る()
    {
        using var dir = new TempDirectory();
        using var service = await ServiceAsync(
            dir, TestData.SimpleEvent(extra: "RRULE:FREQ=DAILY;COUNT=5\r\n" + Alarm(":-PT15M")));
        var clock = new Clock(Jst(9, 11, 12));
        var scheduler = new AlarmScheduler(service, () => clock.Now);
        scheduler.Check();

        await MoveAsync(service, Jst(9, 10, 12, 10));

        Assert.Equal(Jst(9, 11, 12, 10), Assert.Single(scheduler.Check()).Occurrence.Start);
        Assert.Equal(Jst(9, 12, 11, 55), scheduler.Next);
    }

    [Theory]
    [InlineData("件名だけ変えた")]
    [InlineData("もう始まっている時刻に変えた")]
    [InlineData("通知をオフにしている間に変えた")]
    public async Task 開始がこれからの時刻に変わったのでなければ過ぎた通知は鳴らない(string how)
    {
        using var dir = new TempDirectory();
        using var service = await ServiceAsync(dir, TestData.SimpleEvent(extra: Alarm(":-PT15M")));
        var clock = new Clock(Jst(9, 10, 9, 50)); // 9:45 の通知は、起動したときにはもう過ぎている
        var scheduler = new AlarmScheduler(service, () => clock.Now);
        scheduler.Check();

        switch (how)
        {
            case "件名だけ変えた":
                await MoveAsync(service, Jst(9, 10, 10), d => d.Summary = "変更後");
                break;
            case "もう始まっている時刻に変えた":
                await MoveAsync(service, Jst(9, 10, 9, 40));
                break;
            default:
                service.NotificationsEnabled = false;
                await MoveAsync(service, Jst(9, 10, 9, 55));
                Assert.Empty(scheduler.Check());
                service.NotificationsEnabled = true;
                break;
        }

        Assert.Empty(scheduler.Check());
    }

    [Fact]
    public async Task オフにして戻すまで確認が無くてもオフの間の変更では鳴らず戻した後の変更では鳴る()
    {
        using var dir = new TempDirectory();
        using var service = await ServiceAsync(dir, TestData.SimpleEvent(extra: Alarm(":-PT15M")));
        var clock = new Clock(Jst(9, 10, 9, 50));
        var scheduler = new AlarmScheduler(service, () => clock.Now);
        scheduler.Check();

        service.NotificationsEnabled = false;
        await MoveAsync(service, Jst(9, 10, 9, 55));
        service.NotificationsEnabled = true;
        Assert.Empty(scheduler.Check());

        await MoveAsync(service, Jst(9, 10, 10, 0));
        Assert.Equal(Jst(9, 10, 10), Assert.Single(scheduler.Check()).Occurrence.Start);
    }

    [Theory]
    [InlineData(12, 20)] // まだ始まっていない
    [InlineData(12, 5)] // 確認が遅れるうちに始まった
    public async Task 開始を変えて前の確認の後に過ぎた通知が2つあっても1度だけ鳴る(int hour, int minute)
    {
        using var dir = new TempDirectory();
        using var service = await ServiceAsync(dir, TestData.SimpleEvent(
            start: "20260910T140000", end: "20260910T150000",
            extra: string.Join("\r\n", Alarm(":-PT15M"), Alarm(":-PT10M"), Alarm(":PT15M"))));
        var clock = new Clock(Jst(9, 10, 11, 45));
        var scheduler = new AlarmScheduler(service, () => clock.Now);
        scheduler.Check();

        clock.Now = Jst(9, 10, 12, 10);
        var start = Jst(9, 10, hour, minute);
        await MoveAsync(service, start);

        Assert.Equal(start.AddMinutes(-10), Assert.Single(scheduler.Check()).FireAt);
        Assert.Equal(start.AddMinutes(15), scheduler.Next);
        Assert.Empty(scheduler.Check());
    }

    [Fact]
    public async Task 開始が変わっていない予定は止まっていた間に過ぎた通知をどれも鳴らす()
    {
        using var dir = new TempDirectory();
        using var service = await ServiceAsync(dir, TestData.SimpleEvent(
            extra: Alarm(":-PT30M") + "\r\n" + Alarm(":-PT15M")));
        var clock = new Clock(Jst(9, 10, 9));
        var scheduler = new AlarmScheduler(service, () => clock.Now);
        scheduler.Check();

        clock.Now = Jst(9, 10, 9, 50);
        await MoveAsync(service, Jst(9, 10, 10), d => d.Summary = "変更後");

        Assert.Equal(new[] { Jst(9, 10, 9, 30), Jst(9, 10, 9, 45) }, scheduler.Check().Select(n => n.FireAt));
    }

    private static Task MoveAsync(CalendarService service, DateTimeOffset start, Action<EventDraft>? edit = null)
    {
        var e = service.Store.GetSnapshot(service.Sources.Single().Id)!.Groups.Values.Single().Master;
        var draft = EventDraft.FromEvent(e, service.Store.TimeZones, service.EffectiveAlarms(e), service.AlarmDefaults);
        var length = draft.End - draft.Start;
        draft.Start = start.DateTime;
        draft.End = draft.Start + length;
        edit?.Invoke(draft);
        return service.SaveEventAsync(draft);
    }

    [Fact]
    public async Task 通知の設定は再起動後も残る()
    {
        using var dir = new TempDirectory();
        using (var service = await ServiceAsync(dir))
        {
            service.NotificationsEnabled = false;
            service.AlarmDefaults = new AlarmDefaults(
                new[] { EventAlarm.Before(60), EventAlarm.Before(5) }, Defaults.AllDay);
            service.SetAlarmOptions(service.Sources.Single().Id, ringImported: false, applyDefault: true);
        }

        using var again = new CalendarService(new SettingsStore(dir.Path), new CalendarStore(TestData.TokyoResolver()));
        again.LoadSettings();

        Assert.False(again.NotificationsEnabled);
        Assert.Equal(new[] { EventAlarm.Before(60), EventAlarm.Before(5) }, again.AlarmDefaults.Timed);
        Assert.Equal(Defaults.AllDay, again.AlarmDefaults.AllDay);
        Assert.False(again.Sources.Single().RingImportedAlarms);
        Assert.True(again.Sources.Single().ApplyDefaultAlarms);
    }

    [Fact]
    public async Task 初期設定は15分前で終日はなし()
    {
        using var dir = new TempDirectory();
        using var service = await ServiceAsync(dir);

        Assert.True(service.NotificationsEnabled);
        Assert.Equal(new[] { EventAlarm.Before(15) }, service.AlarmDefaults.Timed);
        Assert.Empty(service.AlarmDefaults.AllDay);
        Assert.True(service.Sources.Single().RingImportedAlarms);
        Assert.False(service.Sources.Single().ApplyDefaultAlarms);
    }

    // -------------------------------------------------------------------- 下書き

    [Fact]
    public void 新規の予定には終日かどうかに合う既定が入る()
    {
        var draft = EventDraft.ForNew(Id, new DateOnly(2026, 9, 10), LocalNow, defaults: Defaults);
        draft.Summary = "x";

        Assert.Equal(Defaults.Timed, draft.ToEvent(TestData.TokyoResolver()).Alarms);
        draft.IsAllDay = true;
        Assert.Equal(Defaults.AllDay, draft.ToEvent(TestData.TokyoResolver()).Alarms);
    }

    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 2)]
    public void 上限を超える通知は保存できない(bool allDay, int count)
    {
        var alarms = Enumerable.Range(1, count).Select(EventAlarm.Before).ToArray();
        var draft = EventDraft.ForNew(Id, new DateOnly(2026, 9, 10), LocalNow, allDay: allDay, defaults: new AlarmDefaults(alarms, alarms));
        draft.Summary = "x";

        Assert.NotNull(draft.Validate());
    }

    [Fact]
    public void 取り込んだ通知は変えなければ上限を超えていてもそのまま残る()
    {
        var original = ParseOne(TestData.SimpleEvent(
            extra: string.Join("\r\n", Alarm(":-PT5M"), Alarm(":-PT10M"), Alarm(":-PT20M"))));
        var draft = EventDraft.FromEvent(original, TestData.TokyoResolver());
        draft.Summary = "件名だけ変えた";

        var saved = draft.ToEvent(TestData.TokyoResolver());

        Assert.Equal(original.Alarms, saved.Alarms);
        Assert.False(saved.AlarmsEdited);
    }

    // -------------------------------------------------------------- 入力欄と表示

    [Fact]
    public void 選択肢に無い今の値も選べる()
    {
        Assert.Equal(AlarmPlanner.TimedChoices.Count + 1, AlarmChoices.Timed(EventAlarm.Before(15)).Count);
        Assert.Equal("45 分前", AlarmChoices.Timed(EventAlarm.Before(45))[^1].Label);

        var nine = TimeSpan.FromHours(9);
        Assert.Equal(3, AlarmChoices.AllDay(EventAlarm.AllDay(true, nine), nine).Count);
        Assert.Equal("2 日前 9:00", AlarmChoices.AllDay(new EventAlarm(TimeSpan.FromHours(-39)), nine)[^1].Label);
    }

    [Theory]
    [InlineData(0, false, "開始時刻")]
    [InlineData(-90, false, "1 時間 30 分前")]
    [InlineData(-1440, false, "1 日前")]
    [InlineData(-900, true, "前日 9:00")]
    [InlineData(540, true, "当日 9:00")]
    public void 通知の説明(int minutes, bool allDay, string expected) =>
        Assert.Equal(expected, new EventAlarm(TimeSpan.FromMinutes(minutes)).Describe(allDay));

    [Fact]
    public void トーストに件名と日時と場所を出しクリックで開く日を持つ()
    {
        var notice = Assert.Single(Between(
            TestData.SimpleEvent(summary: "A <B> & C", extra: "LOCATION:会議室\r\n" + Alarm(":-PT15M")),
            Jst(9, 10, 0), Jst(9, 11, 0)));

        var toast = System.Xml.Linq.XElement.Parse(AlarmToast.Xml(notice, new DateOnly(2026, 9, 10)));

        Assert.Equal(
            new[] { "A <B> & C", "今日 10:00 - 11:00", "会議室" }, toast.Descendants("text").Select(t => t.Value));
        Assert.Equal(new DateOnly(2026, 9, 10), AlarmToast.ParseLaunch(toast.Attribute("launch")!.Value));
        Assert.Null(AlarmToast.ParseLaunch("dismiss"));
        Assert.InRange(AlarmToast.Tag(notice).Length, 1, 64);
    }
}
