using Calendar.Core.Models;

namespace Calendar.Core.Services;

/// <summary>
/// 通知領域から開くミニカレンダー 1 か月分の表示内容。
///
/// 常駐中のメモリを抑えるため、予定を載せるのは**今月だけ**とし、ほかの月は祝日だけを載せる。
/// 今月でも、前後の月にはみ出したセルには予定を載せない（祝日は載せる）。
/// </summary>
public sealed class MiniCalendarMonth
{
    /// <summary>表示する月（1 日）。</summary>
    public required DateOnly Month { get; init; }

    /// <summary>グリッド左上の日付（日曜始まり）。</summary>
    public required DateOnly GridStart { get; init; }

    /// <summary>グリッドの週数（5 か 6）。</summary>
    public required int Weeks { get; init; }

    /// <summary>予定を載せたか（今月なら true）。</summary>
    public required bool IncludesEvents { get; init; }

    public required IReadOnlyDictionary<DateOnly, string> Holidays { get; init; }

    /// <summary>日付ごとの予定（祝日カレンダーを除く）。今月以外は空。</summary>
    public required IReadOnlyDictionary<DateOnly, IReadOnlyList<EventOccurrence>> Events { get; init; }

    /// <summary>
    /// 今日の予定（祝日カレンダーを除く・開始順）。月表示の下の一覧に使う。
    /// どの月を表示していても今日の分を載せる（今日は必ず「今月」なので、今月だけ予定を載せる方針と矛盾しない）。
    /// </summary>
    public required IReadOnlyList<EventOccurrence> TodayEvents { get; init; }

    /// <summary>今日が祝日ならその名前。</summary>
    public string? TodayHoliday { get; init; }

    public DateOnly GridEnd => GridStart.AddDays(Weeks * 7);

    /// <summary>今月を基準に <paramref name="monthOffset"/> か月ずらした月を組み立てる。</summary>
    public static MiniCalendarMonth Build(CalendarService service, DateOnly today, int monthOffset = 0)
    {
        ArgumentNullException.ThrowIfNull(service);

        var month = new DateOnly(today.Year, today.Month, 1).AddMonths(monthOffset);
        var weeks = MonthCellLayout.WeekCount(month.Year, month.Month);
        var gridStart = month.AddDays(-(int)month.DayOfWeek);
        var gridEnd = gridStart.AddDays(weeks * 7);
        var includesEvents = monthOffset == 0;

        var sources = service.Sources.Where(s => s.IsVisible).ToArray();
        var holidayIds = sources.Where(s => s.IsHolidayCalendar).Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var eventIds = includesEvents
            ? sources.Where(s => !s.IsHolidayCalendar).Select(s => s.Id).ToHashSet(StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);

        var store = service.Store;
        var holidays = new Dictionary<DateOnly, string>();
        if (holidayIds.Count > 0)
        {
            var (from, to) = LocalRange(store, gridStart, gridEnd);
            foreach (var o in store.GetOccurrences(from, to, holidayIds.Contains))
            {
                holidays.TryAdd(DateOnly.FromDateTime(o.Start.DateTime), o.Summary);
            }
        }

        // 今日の一覧。表示中の月に関わらず今日の分だけを読む。
        var todayEventIds = sources.Where(s => !s.IsHolidayCalendar).Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var (todayFrom, todayTo) = LocalRange(store, today, today.AddDays(1));
        var todayEvents = todayEventIds.Count == 0
            ? Array.Empty<EventOccurrence>()
            : store.GetOccurrences(todayFrom, todayTo, todayEventIds.Contains).ToArray();
        var todayHoliday = holidayIds.Count == 0
            ? null
            : store.GetOccurrences(todayFrom, todayTo, holidayIds.Contains).FirstOrDefault()?.Summary;

        var events = new Dictionary<DateOnly, IReadOnlyList<EventOccurrence>>();
        if (eventIds.Count > 0)
        {
            var monthEnd = month.AddMonths(1);
            var (from, to) = LocalRange(store, month, monthEnd);
            var buckets = new Dictionary<DateOnly, List<EventOccurrence>>();
            foreach (var o in store.GetOccurrences(from, to, eventIds.Contains))
            {
                // 複数日にまたがる予定は各日に載せる。
                var first = DateOnly.FromDateTime(o.Start.DateTime);
                var lastMoment = o.End > o.Start ? o.End.AddTicks(-1) : o.Start;
                var last = DateOnly.FromDateTime(lastMoment.DateTime);
                for (var d = first; d <= last; d = d.AddDays(1))
                {
                    if (d < month || d >= monthEnd)
                    {
                        continue;
                    }

                    if (!buckets.TryGetValue(d, out var list))
                    {
                        list = new List<EventOccurrence>();
                        buckets[d] = list;
                    }

                    list.Add(o);
                }
            }

            foreach (var (d, list) in buckets)
            {
                events[d] = list;
            }
        }

        return new MiniCalendarMonth
        {
            Month = month,
            GridStart = gridStart,
            Weeks = weeks,
            IncludesEvents = includesEvents,
            Holidays = holidays,
            Events = events,
            TodayEvents = todayEvents,
            TodayHoliday = todayHoliday,
        };
    }

    private static (DateTimeOffset From, DateTimeOffset To) LocalRange(
        CalendarStore store, DateOnly from, DateOnly toExclusive)
    {
        var tz = store.TimeZones.LocalTimeZone;
        var start = from.ToDateTime(TimeOnly.MinValue);
        var end = toExclusive.ToDateTime(TimeOnly.MinValue);
        return (new DateTimeOffset(start, tz.GetUtcOffset(start)), new DateTimeOffset(end, tz.GetUtcOffset(end)));
    }
}
