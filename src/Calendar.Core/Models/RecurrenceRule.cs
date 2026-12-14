using System.Globalization;

namespace Calendar.Core.Models;

public enum RecurrenceFrequency
{
    Daily,
    Weekly,
    Monthly,
    Yearly,
}

/// <summary>BYDAY の 1 要素。<c>2MO</c>（第2月曜）や <c>-1FR</c>（最終金曜）を表す。</summary>
public readonly record struct WeekDayNum(int Ordinal, DayOfWeek Day)
{
    /// <summary>序数指定なし（毎週その曜日）。</summary>
    public bool IsEveryOccurrence => Ordinal == 0;
}

/// <summary>RFC 5545 §3.3.10 RRULE。要求 2.7 の範囲を対象とする。</summary>
public sealed class RecurrenceRule
{
    public RecurrenceFrequency Frequency { get; init; } = RecurrenceFrequency.Daily;

    public int Interval { get; init; } = 1;

    public int? Count { get; init; }

    public CalDateTime? Until { get; init; }

    public IReadOnlyList<WeekDayNum> ByDay { get; init; } = Array.Empty<WeekDayNum>();

    public IReadOnlyList<int> ByMonthDay { get; init; } = Array.Empty<int>();

    public IReadOnlyList<int> ByMonth { get; init; } = Array.Empty<int>();

    public IReadOnlyList<int> BySetPos { get; init; } = Array.Empty<int>();

    public DayOfWeek WeekStart { get; init; } = DayOfWeek.Monday;

    /// <summary>元の RRULE 文字列（ICS への書き戻し用）。</summary>
    public string? Raw { get; init; }

    public static bool TryParse(string? text, out RecurrenceRule? rule)
    {
        rule = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        RecurrenceFrequency? freq = null;
        var interval = 1;
        int? count = null;
        CalDateTime? until = null;
        var byDay = new List<WeekDayNum>();
        var byMonthDay = new List<int>();
        var byMonth = new List<int>();
        var bySetPos = new List<int>();
        var wkst = DayOfWeek.Monday;

        foreach (var part in text.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0)
            {
                continue;
            }

            var name = part[..eq].Trim().ToUpperInvariant();
            var value = part[(eq + 1)..].Trim();
            if (value.Length == 0)
            {
                continue;
            }

            switch (name)
            {
                case "FREQ":
                    freq = value.ToUpperInvariant() switch
                    {
                        "DAILY" => RecurrenceFrequency.Daily,
                        "WEEKLY" => RecurrenceFrequency.Weekly,
                        "MONTHLY" => RecurrenceFrequency.Monthly,
                        "YEARLY" => RecurrenceFrequency.Yearly,
                        _ => null,
                    };
                    break;

                case "INTERVAL":
                    if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var iv) && iv > 0)
                    {
                        interval = iv;
                    }

                    break;

                case "COUNT":
                    if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var c) && c > 0)
                    {
                        count = c;
                    }

                    break;

                case "UNTIL":
                    if (CalDateTime.TryParse(value, null, out var u))
                    {
                        until = u;
                    }

                    break;

                case "BYDAY":
                    foreach (var token in value.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (TryParseWeekDayNum(token.Trim(), out var wd))
                        {
                            byDay.Add(wd);
                        }
                    }

                    break;

                case "BYMONTHDAY":
                    AddInts(value, byMonthDay);
                    break;

                case "BYMONTH":
                    AddInts(value, byMonth);
                    break;

                case "BYSETPOS":
                    AddInts(value, bySetPos);
                    break;

                case "WKST":
                    if (TryParseDay(value, out var start))
                    {
                        wkst = start;
                    }

                    break;
            }
        }

        if (freq is null)
        {
            return false;
        }

        rule = new RecurrenceRule
        {
            Frequency = freq.Value,
            Interval = interval,
            Count = count,
            Until = until,
            ByDay = byDay,
            ByMonthDay = byMonthDay,
            ByMonth = byMonth,
            BySetPos = bySetPos,
            WeekStart = wkst,
            Raw = text,
        };
        return true;
    }

    private static void AddInts(string value, List<int> target)
    {
        foreach (var token in value.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            if (int.TryParse(token.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n != 0)
            {
                target.Add(n);
            }
        }
    }

    private static bool TryParseWeekDayNum(string token, out WeekDayNum result)
    {
        result = default;
        if (token.Length < 2)
        {
            return false;
        }

        var dayPart = token[^2..];
        var ordinalPart = token[..^2];
        if (!TryParseDay(dayPart, out var day))
        {
            return false;
        }

        var ordinal = 0;
        if (ordinalPart.Length > 0 &&
            !int.TryParse(ordinalPart, NumberStyles.Integer, CultureInfo.InvariantCulture, out ordinal))
        {
            return false;
        }

        result = new WeekDayNum(ordinal, day);
        return true;
    }

    private static bool TryParseDay(string token, out DayOfWeek day)
    {
        switch (token.Trim().ToUpperInvariant())
        {
            case "SU": day = DayOfWeek.Sunday; return true;
            case "MO": day = DayOfWeek.Monday; return true;
            case "TU": day = DayOfWeek.Tuesday; return true;
            case "WE": day = DayOfWeek.Wednesday; return true;
            case "TH": day = DayOfWeek.Thursday; return true;
            case "FR": day = DayOfWeek.Friday; return true;
            case "SA": day = DayOfWeek.Saturday; return true;
            default: day = DayOfWeek.Monday; return false;
        }
    }
}
