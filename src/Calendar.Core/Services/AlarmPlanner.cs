using Calendar.Core.Ics;
using Calendar.Core.Models;

namespace Calendar.Core.Services;

/// <summary>鳴らす通知 1 件。どの予定のどの回かと、鳴らす時刻。</summary>
public sealed record AlarmNotice(EventOccurrence Occurrence, EventAlarm Alarm, DateTimeOffset FireAt)
{
    /// <summary>同じ予定・回・鳴らす時刻の通知を見分ける目印。</summary>
    public string Key => Fnv1a.Compute(
        $"{Occurrence.SourceId}|{Occurrence.Uid}|{Occurrence.Start.UtcTicks}|{FireAt.UtcTicks}").ToString("x16");
}

/// <summary>既定の通知（設定画面の「通知」タブ）。</summary>
/// <param name="Timed">時間指定の予定（最大 <see cref="AlarmPlanner.MaxTimed"/> 件）。</param>
/// <param name="AllDay">終日の予定（最大 <see cref="AlarmPlanner.MaxAllDay"/> 件）。</param>
public sealed record AlarmDefaults(IReadOnlyList<EventAlarm> Timed, IReadOnlyList<EventAlarm> AllDay)
{
    public static AlarmDefaults None { get; } = new(Array.Empty<EventAlarm>(), Array.Empty<EventAlarm>());

    public IReadOnlyList<EventAlarm> For(bool allDay) => allDay ? AllDay : Timed;
}

/// <summary>
/// 予定の通知をいつ鳴らすかを求める。画面と時計から切り離してテストする。
/// </summary>
public static class AlarmPlanner
{
    /// <summary>時間指定の予定に設定できる通知の数。</summary>
    public const int MaxTimed = 2;

    /// <summary>終日の予定に設定できる通知の数。</summary>
    public const int MaxAllDay = 1;

    /// <summary>時間指定の予定で選べる「何分前」。0 は開始時刻。</summary>
    public static IReadOnlyList<int> TimedChoices { get; } = new[] { 0, 5, 10, 15, 30, 60, 120, 1440 };

    /// <summary>
    /// 予定に実際に効く通知。
    ///
    /// - アプリで通知を設定した予定（<see cref="CalendarEvent.AlarmsEdited"/>）は、設定したとおり（無しなら鳴らさない）
    /// - 取り込んだ予定に通知が付いていれば、カレンダーの設定 <see cref="CalendarSource.RingImportedAlarms"/> がオンのときだけ鳴らす
    /// - 取り込んだ予定に通知が無ければ、<see cref="CalendarSource.ApplyDefaultAlarms"/> がオンのときだけ既定の通知を当てる
    /// </summary>
    public static IReadOnlyList<EventAlarm> Effective(CalendarEvent e, CalendarSource source, AlarmDefaults defaults)
    {
        if (e.AlarmsEdited)
        {
            return e.Alarms;
        }

        if (e.Alarms.Count > 0)
        {
            return source.RingImportedAlarms ? e.Alarms : Array.Empty<EventAlarm>();
        }

        return source.ApplyDefaultAlarms ? defaults.For(e.IsAllDay) : Array.Empty<EventAlarm>();
    }

    /// <summary>
    /// <paramref name="after"/> より後、<paramref name="until"/> 以前に鳴る通知を、鳴る順に返す。
    /// 繰り返し予定は各回、例外回はその回の日時と通知で求める。取り消した予定は含まない。
    /// </summary>
    public static IReadOnlyList<AlarmNotice> Between(
        CalendarStore store, IEnumerable<CalendarSource> sources, AlarmDefaults defaults,
        DateTimeOffset after, DateTimeOffset until)
    {
        var result = new List<AlarmNotice>();
        foreach (var source in sources)
        {
            if (store.GetSnapshot(source.Id) is not { } snapshot)
            {
                continue;
            }

            foreach (var group in snapshot.Groups.Values)
            {
                AddGroup(result, group, source, defaults, after, until, store.TimeZones);
            }
        }

        result.Sort(static (a, b) =>
        {
            var c = a.FireAt.CompareTo(b.FireAt);
            return c != 0 ? c : a.Occurrence.Start.CompareTo(b.Occurrence.Start);
        });
        return result;
    }

    /// <summary>
    /// 開始が変わった回について、鳴らす時刻を過ぎた通知を、回ごとに 1 件（最も遅いもの）返す。
    /// <paramref name="previous"/> に無かった予定と、同じ時刻に始まる回が前からあったものは含まない。
    /// もう始まった回は、<paramref name="checkedAt"/> より後に過ぎた通知があるものだけを返す。
    /// </summary>
    /// <param name="previous">カレンダーごとの、変わる前の内容。</param>
    /// <param name="after">さかのぼる限り。</param>
    /// <param name="checkedAt">前に確かめた時刻。</param>
    public static IReadOnlyList<AlarmNotice> PassedByMove(
        CalendarStore store, IEnumerable<CalendarSource> sources, AlarmDefaults defaults,
        IReadOnlyDictionary<string, SourceSnapshot> previous, DateTimeOffset after, DateTimeOffset checkedAt, DateTimeOffset now)
    {
        var result = new List<AlarmNotice>();
        foreach (var source in sources)
        {
            if (store.GetSnapshot(source.Id) is not { } current ||
                !previous.TryGetValue(source.Id, out var before) || ReferenceEquals(before, current))
            {
                continue;
            }

            foreach (var (uid, group) in current.Groups)
            {
                if (!before.Groups.TryGetValue(uid, out var old) ||
                    SourceSnapshot.Signature(old) == SourceSnapshot.Signature(group))
                {
                    continue;
                }

                var notices = new List<AlarmNotice>();
                AddGroup(notices, group, source, defaults, after, now, store.TimeZones);
                result.AddRange(notices
                    .GroupBy(n => n.Occurrence.Start)
                    .Select(g => g.MaxBy(n => n.FireAt)!)
                    .Where(n => (n.Occurrence.Start > now || n.FireAt > checkedAt) &&
                                !StartsAt(old, n.Occurrence.Start, store.TimeZones)));
            }
        }

        return result;
    }

    private static bool StartsAt(EventGroup group, DateTimeOffset start, TimeZoneResolver timeZones) =>
        RecurrenceExpander.Expand(group, start.AddSeconds(-1), start.AddSeconds(1), timeZones).Any(o => o.Start == start);

    private static void AddGroup(
        List<AlarmNotice> result, EventGroup group, CalendarSource source, AlarmDefaults defaults,
        DateTimeOffset after, DateTimeOffset until, TimeZoneResolver timeZones)
    {
        var members = group.Overrides.Prepend(group.Master).ToArray();
        var relative = members
            .SelectMany(e => Effective(e, source, defaults).Where(a => a.At is null)
                .Select(a => a.FromEnd ? a.Offset + e.Duration : a.Offset))
            .ToArray();

        if (relative.Length > 0)
        {
            // 鳴る時刻 = 開始 + 差 なので、期間を差の分だけ逆にずらした範囲に始まる回だけを展開する。
            // 夏時間の切り替わりで差がずれる分の余裕を 1 日ずつ取り、最後に鳴る時刻で絞る。
            var from = after - relative.Max() - TimeSpan.FromDays(1);
            var to = until - relative.Min() + TimeSpan.FromDays(1);
            foreach (var occurrence in RecurrenceExpander.Expand(group, from, to, timeZones))
            {
                foreach (var alarm in Effective(occurrence.Event, source, defaults).Where(a => a.At is null))
                {
                    Add(occurrence, alarm, FireTime(occurrence, alarm, timeZones));
                }
            }
        }

        // 日時そのものの指定は、繰り返し予定でも 1 度だけ鳴る。
        foreach (var e in members.Where(e => !e.IsCancelled))
        {
            foreach (var alarm in Effective(e, source, defaults).Where(a => a.At is not null))
            {
                var start = timeZones.ToLocal(e.Start);
                Add(new EventOccurrence { Event = e, Start = start, End = start + e.Duration },
                    alarm, timeZones.ToLocal(alarm.At!.Value));
            }
        }

        void Add(EventOccurrence occurrence, EventAlarm alarm, DateTimeOffset fireAt)
        {
            if (fireAt > after && fireAt <= until)
            {
                result.Add(new AlarmNotice(occurrence, alarm, fireAt));
            }
        }
    }

    private static DateTimeOffset FireTime(EventOccurrence occurrence, EventAlarm alarm, TimeZoneResolver timeZones)
    {
        var origin = alarm.FromEnd ? occurrence.End : occurrence.Start;
        if (!occurrence.IsAllDay)
        {
            return origin + alarm.Offset;
        }

        // 終日は「前日 9:00」のような壁時計の時刻なので、差を足してから時差を付ける。
        var wall = origin.DateTime + alarm.Offset;
        return new DateTimeOffset(wall, timeZones.LocalTimeZone.GetUtcOffset(wall));
    }
}
