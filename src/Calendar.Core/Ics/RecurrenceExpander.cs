using Calendar.Core.Models;

namespace Calendar.Core.Ics;

/// <summary>
/// RRULE / EXDATE / RECURRENCE-ID を指定期間だけ展開する（要求 2.7）。
/// 無限ルールでも計算量が表示期間に比例するよう、期間を必須引数にしている。
/// </summary>
public static class RecurrenceExpander
{
    /// <summary>1 グループあたりの生成上限（暴走防止）。</summary>
    public const int MaxOccurrences = 10_000;

    /// <summary>候補走査の上限。</summary>
    private const int MaxCandidateIterations = 500_000;

    /// <summary>タイムゾーン差を吸収するための壁時計側の余裕。</summary>
    private static readonly TimeSpan WindowSlack = TimeSpan.FromDays(2);

    public static IReadOnlyList<EventOccurrence> Expand(
        EventGroup group,
        DateTimeOffset windowStart,
        DateTimeOffset windowEnd,
        TimeZoneResolver timeZones)
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(timeZones);

        var master = group.Master;
        var result = new List<EventOccurrence>();

        var overrides = new Dictionary<DateTime, CalendarEvent>();
        foreach (var ov in group.Overrides)
        {
            if (ov.RecurrenceId is { } rid)
            {
                overrides[rid.Value] = ov;
            }
        }

        var matched = new HashSet<DateTime>();

        if (master.Rule is null)
        {
            if (!master.IsCancelled)
            {
                AddIfInWindow(result, master, master.Start, master.Duration, windowStart, windowEnd, timeZones);
            }
        }
        else
        {
            var duration = master.Duration;
            foreach (var startWall in EnumerateStarts(master, windowEnd + WindowSlack))
            {
                if (result.Count >= MaxOccurrences)
                {
                    break;
                }

                if (overrides.TryGetValue(startWall, out var replacement))
                {
                    matched.Add(startWall);
                    if (!replacement.IsCancelled)
                    {
                        AddIfInWindow(result, replacement, replacement.Start, replacement.Duration,
                            windowStart, windowEnd, timeZones);
                    }

                    continue;
                }

                if (master.IsCancelled)
                {
                    continue;
                }

                AddIfInWindow(result, master, master.Start.WithValue(startWall), duration,
                    windowStart, windowEnd, timeZones);
            }
        }

        // 展開結果に対応する回が見つからなかった RECURRENCE-ID も表示対象にする。
        foreach (var (key, ov) in overrides)
        {
            if (matched.Contains(key) || ov.IsCancelled)
            {
                continue;
            }

            AddIfInWindow(result, ov, ov.Start, ov.Duration, windowStart, windowEnd, timeZones);
        }

        result.Sort(static (a, b) => a.Start.CompareTo(b.Start));
        return result;
    }

    private static void AddIfInWindow(
        List<EventOccurrence> result,
        CalendarEvent source,
        CalDateTime start,
        TimeSpan duration,
        DateTimeOffset windowStart,
        DateTimeOffset windowEnd,
        TimeZoneResolver timeZones)
    {
        var localStart = timeZones.ToLocal(start);
        var localEnd = localStart + duration;

        // [windowStart, windowEnd) と交差するか。長さ 0 の予定は開始時刻だけで判定する。
        var intersects = localStart < windowEnd &&
                         (localEnd > windowStart || (duration == TimeSpan.Zero && localStart >= windowStart));
        if (!intersects)
        {
            return;
        }

        result.Add(new EventOccurrence
        {
            Event = source,
            Start = localStart,
            End = localEnd,
        });
    }

    /// <summary>DTSTART から <paramref name="limit"/> までの開始壁時計時刻を列挙する。</summary>
    public static IEnumerable<DateTime> EnumerateStarts(CalendarEvent master, DateTimeOffset limit)
    {
        var rule = master.Rule;
        if (rule is null)
        {
            yield return master.Start.Value;
            yield break;
        }

        var dtStart = master.Start.Value;
        var timeOfDay = dtStart.TimeOfDay;
        var limitWall = limit.DateTime.Date.AddDays(1);
        var untilWall = rule.Until?.Value;
        var exDates = master.ExDates;

        var emitted = 0;
        var iterations = 0;
        var periodStart = GetPeriodStart(dtStart.Date, rule);

        while (true)
        {
            if (++iterations > MaxCandidateIterations || emitted >= MaxOccurrences)
            {
                yield break;
            }

            if (periodStart > limitWall)
            {
                yield break;
            }

            var candidates = GetCandidates(periodStart, rule, dtStart);
            ApplySetPos(candidates, rule);

            foreach (var day in candidates)
            {
                var candidate = day.Date + timeOfDay;
                if (candidate < dtStart)
                {
                    continue;
                }

                if (untilWall.HasValue && candidate > untilWall.Value)
                {
                    yield break;
                }

                emitted++;
                if (rule.Count.HasValue && emitted > rule.Count.Value)
                {
                    yield break;
                }

                if (IsExcluded(exDates, candidate))
                {
                    continue;
                }

                yield return candidate;

                if (candidate > limitWall)
                {
                    // COUNT / UNTIL の通算はここまでで十分。
                    yield break;
                }
            }

            periodStart = Advance(periodStart, rule);
        }
    }

    private static bool IsExcluded(IReadOnlyList<CalDateTime> exDates, DateTime candidate)
    {
        for (var i = 0; i < exDates.Count; i++)
        {
            var ex = exDates[i];
            if (ex.IsDate)
            {
                if (ex.Value.Date == candidate.Date)
                {
                    return true;
                }
            }
            else if (ex.Value == candidate)
            {
                return true;
            }
        }

        return false;
    }

    private static DateTime GetPeriodStart(DateTime start, RecurrenceRule rule) => rule.Frequency switch
    {
        RecurrenceFrequency.Daily => start,
        RecurrenceFrequency.Weekly => StartOfWeek(start, rule.WeekStart),
        RecurrenceFrequency.Monthly => new DateTime(start.Year, start.Month, 1),
        RecurrenceFrequency.Yearly => new DateTime(start.Year, 1, 1),
        _ => start,
    };

    private static DateTime Advance(DateTime periodStart, RecurrenceRule rule) => rule.Frequency switch
    {
        RecurrenceFrequency.Daily => periodStart.AddDays(rule.Interval),
        RecurrenceFrequency.Weekly => periodStart.AddDays(7 * rule.Interval),
        RecurrenceFrequency.Monthly => periodStart.AddMonths(rule.Interval),
        RecurrenceFrequency.Yearly => periodStart.AddYears(rule.Interval),
        _ => periodStart.AddDays(rule.Interval),
    };

    private static DateTime StartOfWeek(DateTime date, DayOfWeek weekStart)
    {
        var diff = ((int)date.DayOfWeek - (int)weekStart + 7) % 7;
        return date.Date.AddDays(-diff);
    }

    private static List<DateTime> GetCandidates(DateTime periodStart, RecurrenceRule rule, DateTime dtStart)
    {
        var days = new List<DateTime>();

        switch (rule.Frequency)
        {
            case RecurrenceFrequency.Daily:
                if (MatchesFilters(periodStart, rule, dtStart, dailyMode: true))
                {
                    days.Add(periodStart);
                }

                break;

            case RecurrenceFrequency.Weekly:
            {
                var wanted = rule.ByDay.Count > 0
                    ? rule.ByDay.Select(b => b.Day).ToHashSet()
                    : new HashSet<DayOfWeek> { dtStart.DayOfWeek };

                for (var i = 0; i < 7; i++)
                {
                    var day = periodStart.AddDays(i);
                    if (!wanted.Contains(day.DayOfWeek))
                    {
                        continue;
                    }

                    if (rule.ByMonth.Count > 0 && !rule.ByMonth.Contains(day.Month))
                    {
                        continue;
                    }

                    days.Add(day);
                }

                break;
            }

            case RecurrenceFrequency.Monthly:
                AddMonthCandidates(days, periodStart.Year, periodStart.Month, rule, dtStart);
                break;

            case RecurrenceFrequency.Yearly:
            {
                var months = rule.ByMonth.Count > 0 ? rule.ByMonth : new[] { dtStart.Month };
                foreach (var month in months)
                {
                    if (month is < 1 or > 12)
                    {
                        continue;
                    }

                    AddMonthCandidates(days, periodStart.Year, month, rule, dtStart);
                }

                break;
            }
        }

        days.Sort();
        return days;
    }

    private static void AddMonthCandidates(
        List<DateTime> days, int year, int month, RecurrenceRule rule, DateTime dtStart)
    {
        var daysInMonth = DateTime.DaysInMonth(year, month);

        if (rule.ByMonthDay.Count > 0)
        {
            foreach (var n in rule.ByMonthDay)
            {
                var day = n > 0 ? n : daysInMonth + n + 1;
                if (day >= 1 && day <= daysInMonth)
                {
                    var date = new DateTime(year, month, day);
                    if (rule.ByDay.Count == 0 || rule.ByDay.Any(b => b.Day == date.DayOfWeek))
                    {
                        days.Add(date);
                    }
                }
            }

            return;
        }

        if (rule.ByDay.Count > 0)
        {
            foreach (var spec in rule.ByDay)
            {
                var matches = new List<DateTime>();
                for (var d = 1; d <= daysInMonth; d++)
                {
                    var date = new DateTime(year, month, d);
                    if (date.DayOfWeek == spec.Day)
                    {
                        matches.Add(date);
                    }
                }

                if (spec.IsEveryOccurrence)
                {
                    days.AddRange(matches);
                    continue;
                }

                var index = spec.Ordinal > 0 ? spec.Ordinal - 1 : matches.Count + spec.Ordinal;
                if (index >= 0 && index < matches.Count)
                {
                    days.Add(matches[index]);
                }
            }

            return;
        }

        if (dtStart.Day <= daysInMonth)
        {
            days.Add(new DateTime(year, month, dtStart.Day));
        }
    }

    private static bool MatchesFilters(DateTime date, RecurrenceRule rule, DateTime dtStart, bool dailyMode)
    {
        if (rule.ByMonth.Count > 0 && !rule.ByMonth.Contains(date.Month))
        {
            return false;
        }

        if (rule.ByMonthDay.Count > 0)
        {
            var daysInMonth = DateTime.DaysInMonth(date.Year, date.Month);
            var ok = rule.ByMonthDay.Any(n => (n > 0 ? n : daysInMonth + n + 1) == date.Day);
            if (!ok)
            {
                return false;
            }
        }

        if (dailyMode && rule.ByDay.Count > 0 && !rule.ByDay.Any(b => b.Day == date.DayOfWeek))
        {
            return false;
        }

        _ = dtStart;
        return true;
    }

    private static void ApplySetPos(List<DateTime> candidates, RecurrenceRule rule)
    {
        if (rule.BySetPos.Count == 0 || candidates.Count == 0)
        {
            return;
        }

        var selected = new List<DateTime>();
        foreach (var pos in rule.BySetPos)
        {
            var index = pos > 0 ? pos - 1 : candidates.Count + pos;
            if (index >= 0 && index < candidates.Count)
            {
                selected.Add(candidates[index]);
            }
        }

        candidates.Clear();
        selected.Sort();
        candidates.AddRange(selected.Distinct());
    }
}
