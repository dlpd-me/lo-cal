using Calendar.Core.Ics;

namespace Calendar.Core.Tests;

internal static class TestData
{
    /// <summary>テストを環境非依存にするための固定タイムゾーン（JST）。</summary>
    public static TimeZoneInfo Tokyo { get; } = FindTimeZone("Asia/Tokyo", "Tokyo Standard Time");

    public static TimeZoneInfo NewYork { get; } = FindTimeZone("America/New_York", "Eastern Standard Time");

    public static TimeZoneResolver TokyoResolver() => new(Tokyo);

    private static TimeZoneInfo FindTimeZone(params string[] ids)
    {
        foreach (var id in ids)
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                // 次の候補へ。
            }
        }

        throw new InvalidOperationException($"タイムゾーンが見つかりません: {string.Join(", ", ids)}");
    }

    /// <summary>VCALENDAR で包んだ ICS を作る。</summary>
    public static string Calendar(params string[] veventBodies)
    {
        var events = string.Join("\r\n", veventBodies.Select(b => $"BEGIN:VEVENT\r\n{b}\r\nEND:VEVENT"));
        return "BEGIN:VCALENDAR\r\n" +
               "VERSION:2.0\r\n" +
               "PRODID:-//test//test//EN\r\n" +
               (events.Length > 0 ? events + "\r\n" : string.Empty) +
               "END:VCALENDAR\r\n";
    }

    public static string SimpleEvent(
        string uid = "event-001@example.local",
        string start = "20260910T100000",
        string end = "20260910T110000",
        string summary = "定例会議",
        int sequence = 0,
        string? extra = null)
    {
        var lines = new List<string>
        {
            $"UID:{uid}",
            "DTSTAMP:20260901T000000Z",
            $"DTSTART:{start}",
            $"DTEND:{end}",
            $"SUMMARY:{summary}",
            $"SEQUENCE:{sequence}",
        };
        if (extra is not null)
        {
            lines.Add(extra);
        }

        return string.Join("\r\n", lines);
    }
}
