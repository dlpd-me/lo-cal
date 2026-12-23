using Calendar.Core.Ics;
using Calendar.Core.Models;

namespace Calendar.Core.Services;

/// <summary>
/// 予定の追加・修正で編集する内容。画面の入力欄と 1 対 1 に対応し、
/// 入力の検証と <see cref="CalendarEvent"/> への変換をここで行う（UI からは呼ぶだけ）。
///
/// 日時はローカルの壁時計時刻で持つ。終日予定の <see cref="End"/> は**最終日（その日を含む）**で、
/// ICS の DTEND（翌日・排他）への換算は <see cref="ToEvent"/> が行う。
/// </summary>
public sealed class EventDraft
{
    /// <summary>新規予定の既定の長さ。</summary>
    public static readonly TimeSpan DefaultDuration = TimeSpan.FromHours(1);

    public string SourceId { get; set; } = string.Empty;

    public string Summary { get; set; } = string.Empty;

    public string Location { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public bool IsAllDay { get; set; }

    public DateTime Start { get; set; }

    public DateTime End { get; set; }

    /// <summary>時間指定にしたときの通知（最大 <see cref="AlarmPlanner.MaxTimed"/> 件）。</summary>
    public IReadOnlyList<EventAlarm> TimedAlarms { get; set; } = Array.Empty<EventAlarm>();

    /// <summary>終日にしたときの通知（最大 <see cref="AlarmPlanner.MaxAllDay"/> 件）。</summary>
    public IReadOnlyList<EventAlarm> AllDayAlarms { get; set; } = Array.Empty<EventAlarm>();

    /// <summary>今の「終日」の指定で使う通知。</summary>
    public IReadOnlyList<EventAlarm> Alarms => IsAllDay ? AllDayAlarms : TimedAlarms;

    /// <summary>修正元の予定。null なら新規。</summary>
    public CalendarEvent? Original { get; init; }

    /// <summary>読み込んだときの通知。変えたかどうかの判定に使う。</summary>
    private IReadOnlyList<EventAlarm> LoadedAlarms { get; init; } = Array.Empty<EventAlarm>();

    /// <summary>新規予定を追加するときに選んでいた日と、最初に入れた開始。終日へ切り替えるときに使う。</summary>
    private DateOnly SelectedDate { get; init; }

    private DateTime InitialStart { get; init; }

    /// <summary>時間指定の開始を、最初の値から一度でも変えたか。変えたら <see cref="SelectedDate"/> へは戻さない。</summary>
    private bool _startChanged;

    /// <summary>終日を外したときの終日の日付と、そのとき戻した時間指定の入力。</summary>
    private (DateOnly First, DateOnly Last, DateTime Start, DateTime End)? _lastAllDay;

    public bool IsNew => Original is null;

    /// <summary>繰り返し予定のマスタを修正する（シリーズ全体が対象になる）か。</summary>
    public bool IsSeries => Original is { Rule: not null, RecurrenceId: null };

    /// <summary>
    /// 新規予定の既定値。時刻の指定が無ければ <see cref="DefaultStart"/> から <see cref="DefaultDuration"/>。
    /// </summary>
    /// <param name="now">現在のローカル時刻。</param>
    public static EventDraft ForNew(string sourceId, DateOnly date, DateTime now, int? hour = null, bool allDay = false,
        AlarmDefaults? defaults = null)
    {
        var start = hour is { } h
            ? date.ToDateTime(new TimeOnly(Math.Clamp(h, 0, 23), 0))
            : DefaultStart(date, now);
        var end = start + DefaultDuration;
        if (allDay)
        {
            start = end = date.ToDateTime(TimeOnly.MinValue);
        }

        return new EventDraft
        {
            SelectedDate = date,
            InitialStart = start,
            SourceId = sourceId,
            IsAllDay = allDay,
            Start = start,
            End = end,
            TimedAlarms = defaults?.Timed ?? Array.Empty<EventAlarm>(),
            AllDayAlarms = defaults?.AllDay ?? Array.Empty<EventAlarm>(),
        };
    }

    /// <summary>
    /// 時刻の指定が無い新規予定の開始。現在時刻より後の最初の正時（14:10 でも 14:00 ちょうどでも 15:00）にする。
    ///
    /// 今日の 23 時台は翌日の 0:00 になる。今日以外の日は時刻だけを合わせ、選んだ日は動かさない
    /// （23 時台なら、その日の 0:00）。
    /// </summary>
    public static DateTime DefaultStart(DateOnly date, DateTime now)
    {
        var next = now.Date.AddHours(now.Hour + 1);
        return date == DateOnly.FromDateTime(now) ? next : date.ToDateTime(TimeOnly.FromDateTime(next));
    }

    /// <summary>
    /// 時間指定の入力を終日へ切り替えたときの日付を決める。普段は開始と終了の日をそのまま使う。
    ///
    /// 新規予定で長さが既定のままなら、開始日 1 日だけにする（23:00〜翌 0:00 を 2 日間にしない）。
    /// 開始を一度も変えていなければ、選んでいた日にする（23 時台の既定は翌日の 0:00 なので、そのままでは翌日になる）。
    /// 終日を外してから入力を変えていなければ、外す前の終日の日付へ戻す。
    /// </summary>
    public AllDaySwitch SwitchToAllDay(DateTime start, DateTime end)
    {
        if (_lastAllDay is { } previous && previous.Start == start && previous.End == end)
        {
            return new AllDaySwitch(start, end, previous.First, previous.Last);
        }

        var first = DateOnly.FromDateTime(start);
        var last = DateOnly.FromDateTime(end);
        if (IsNew && end - start == DefaultDuration)
        {
            first = start == InitialStart && !_startChanged ? SelectedDate : first;
            last = first;
        }

        return new AllDaySwitch(start, end, first, last);
    }

    /// <summary>終日を外したときの時間指定の入力を決める。終日の間に変えた日付は、次に終日へ切り替えるときのために覚える。</summary>
    public (DateTime Start, DateTime End) SwitchToTimed(AllDaySwitch change, DateOnly first, DateOnly last)
    {
        ArgumentNullException.ThrowIfNull(change);

        var (start, end) = change.Restore(first, last);
        _startChanged |= first != change.First;
        _lastAllDay = (first, last, start, end);
        return (start, end);
    }

    /// <summary>時間指定の開始か終了が入力で変わったことを伝える。以後の <see cref="SwitchToAllDay"/> は、変えた日付を優先する。</summary>
    public void NoteTimedInput(DateTime start, DateTime end)
    {
        _startChanged |= start != InitialStart;
        if (_lastAllDay is { } previous && (previous.Start != start || previous.End != end))
        {
            _lastAllDay = null;
        }
    }

    /// <summary>既存の予定を編集用に読み込む。日時はローカル時刻へ変換する。</summary>
    /// <param name="alarms">
    /// その予定に実際に効いている通知（<see cref="AlarmPlanner.Effective"/>）。省くと予定に付いている通知。
    /// 画面には、鳴るとおりの内容を出す。
    /// </param>
    /// <param name="defaults">終日と時間指定を切り替えたときに入れる通知。通知の無い予定には入れない。</param>
    public static EventDraft FromEvent(
        CalendarEvent e, TimeZoneResolver timeZones, IReadOnlyList<EventAlarm>? alarms = null, AlarmDefaults? defaults = null)
    {
        ArgumentNullException.ThrowIfNull(e);
        ArgumentNullException.ThrowIfNull(timeZones);

        DateTime start;
        DateTime end;
        if (e.IsAllDay)
        {
            start = e.Start.Value.Date;
            // DTEND は排他。最終日へ戻す（1 日だけの予定なら開始日と同じ）。
            end = e.End.Value.Date > start ? e.End.Value.Date.AddDays(-1) : start;
        }
        else
        {
            start = timeZones.ToLocal(e.Start).DateTime;
            end = timeZones.ToLocal(e.End).DateTime;
        }

        var current = alarms ?? e.Alarms;
        var other = current.Count > 0 ? defaults ?? AlarmDefaults.None : AlarmDefaults.None;
        return new EventDraft
        {
            Original = e,
            LoadedAlarms = current,
            TimedAlarms = e.IsAllDay ? other.Timed : current,
            AllDayAlarms = e.IsAllDay ? current : other.AllDay,
            SourceId = e.SourceId,
            Summary = e.Summary,
            Location = e.Location,
            Description = e.Description,
            IsAllDay = e.IsAllDay,
            Start = start,
            End = end < start ? start : end,
        };
    }

    /// <summary>入力の誤り。問題が無ければ null。</summary>
    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(SourceId))
        {
            return "カレンダーを選んでください。";
        }

        if (string.IsNullOrWhiteSpace(Summary))
        {
            return "件名を入力してください。";
        }

        if (IsAllDay ? End.Date < Start.Date : End < Start)
        {
            return "終了は開始より後にしてください。";
        }

        // 取り込んだ予定には上限より多く付いていることがある。変えていなければそのまま保つ。
        var limit = IsAllDay ? AlarmPlanner.MaxAllDay : AlarmPlanner.MaxTimed;
        if (AlarmsChanged && Alarms.Count > limit)
        {
            return $"通知は{(IsAllDay ? "終日の予定" : "時間を指定した予定")}では {limit} つまでです。";
        }

        return null;
    }

    /// <summary>通知を変えたか。新規、または終日と時間指定を切り替えたときも変えたものとして扱う。</summary>
    private bool AlarmsChanged =>
        Original is not { } o || o.IsAllDay != IsAllDay || !Alarms.SequenceEqual(LoadedAlarms);

    /// <summary>
    /// 保存する予定へ変換する。
    ///
    /// - 新規: UID を採番し、日時はフローティング（ローカル時刻）で持つ
    /// - 修正: UID・繰り返し・例外日・カテゴリなど画面で扱わない項目は引き継ぐ。
    ///   SEQUENCE を 1 上げ、LAST-MODIFIED を付け直す（取り込み時の世代判定で古い情報に戻されないため）。
    ///   日時を変えていなければ元の表現（UTC・TZID 付き）をそのまま保つ
    /// </summary>
    public CalendarEvent ToEvent(TimeZoneResolver timeZones, DateTime? utcNow = null)
    {
        ArgumentNullException.ThrowIfNull(timeZones);
        if (Validate() is { } error)
        {
            throw new InvalidOperationException(error);
        }

        // ICS の日時は秒までしか持てないため、端数を落としておく（書き出し前後で値が変わらないように）。
        var t = utcNow ?? DateTime.UtcNow;
        var now = CalDateTime.FromUtc(new DateTime(t.Year, t.Month, t.Day, t.Hour, t.Minute, t.Second, DateTimeKind.Utc));

        CalDateTime start;
        CalDateTime end;
        if (IsAllDay)
        {
            start = CalDateTime.FromDate(Start.Date);
            end = CalDateTime.FromDate(End.Date.AddDays(1));
        }
        else
        {
            start = KeepOrConvert(Start, Original is { IsAllDay: false } o ? o.Start : null, timeZones);
            end = KeepOrConvert(End, Original is { IsAllDay: false } p ? p.End : null, timeZones);
        }

        var summary = Summary.Trim();
        var location = Location.Trim();
        var description = Description.TrimEnd();

        if (Original is not { } original)
        {
            return new CalendarEvent
            {
                Uid = $"{Guid.NewGuid():n}@calendar.local",
                Summary = summary,
                Location = location,
                Description = description,
                Start = start,
                End = end,
                DtStamp = now,
                LastModified = now,
                Alarms = Alarms.Distinct().ToArray(),
                AlarmsEdited = true,
                SourceId = SourceId,
            };
        }

        return new CalendarEvent
        {
            Uid = original.Uid,
            RecurrenceId = original.RecurrenceId,
            Summary = summary,
            Location = location,
            Description = description,
            Start = start,
            End = end,
            Rule = original.Rule,
            ExDates = original.ExDates,
            Sequence = original.Sequence + 1,
            LastModified = now,
            DtStamp = now,
            Categories = original.Categories,
            Status = original.Status,
            Organizer = original.Organizer,
            Attendees = original.Attendees,
            // 通知を変えていなければ、取り込んだままの扱い（カレンダーごとの設定に従う）を保つ。
            Alarms = AlarmsChanged ? Alarms.Distinct().ToArray() : original.Alarms,
            AlarmsEdited = AlarmsChanged || original.AlarmsEdited,
            SourceId = SourceId,
        };
    }

    /// <summary>
    /// 編集後のローカル時刻を ICS 日時へ戻す。元と同じ瞬間なら元の表現を保ち、
    /// 変わっていれば元と同じ種類（UTC / TZID 付き / フローティング）で表す。
    /// </summary>
    private static CalDateTime KeepOrConvert(DateTime local, CalDateTime? original, TimeZoneResolver timeZones)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        if (original is not { } o)
        {
            return CalDateTime.FromFloating(local);
        }

        if (timeZones.ToLocal(o).DateTime == local)
        {
            return o;
        }

        var offset = timeZones.LocalTimeZone.GetUtcOffset(local);
        var instant = new DateTimeOffset(local, offset);
        switch (o.Kind)
        {
            case CalDateTimeKind.Utc:
                return CalDateTime.FromUtc(DateTime.SpecifyKind(instant.UtcDateTime, DateTimeKind.Utc));

            case CalDateTimeKind.Zoned when timeZones.Resolve(o.TzId) is { } zone:
                var wall = TimeZoneInfo.ConvertTime(instant, zone).DateTime;
                return CalDateTime.FromZoned(DateTime.SpecifyKind(wall, DateTimeKind.Unspecified), o.TzId!);

            default:
                return CalDateTime.FromFloating(local);
        }
    }
}

/// <summary>終日へ切り替える前の時間指定の入力と、切り替えたときの日付（<paramref name="Last"/> はその日を含む）。</summary>
public sealed record AllDaySwitch(DateTime TimedStart, DateTime TimedEnd, DateOnly First, DateOnly Last)
{
    /// <summary>
    /// 終日を外したときの時間指定の入力。日付を変えていなければ切り替える前へ戻す。
    /// 変えていれば、その日付に元の時刻を付ける（終了が開始より前になるときは、元の長さを保つ）。
    /// </summary>
    public (DateTime Start, DateTime End) Restore(DateOnly first, DateOnly last)
    {
        if (first == First && last == Last)
        {
            return (TimedStart, TimedEnd);
        }

        var start = first.ToDateTime(TimeOnly.FromDateTime(TimedStart));
        var end = last.ToDateTime(TimeOnly.FromDateTime(TimedEnd));
        return (start, end < start && first <= last ? start + (TimedEnd - TimedStart) : end);
    }
}
