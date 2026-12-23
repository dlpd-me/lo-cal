using System.Globalization;
using System.Text;
using Calendar.Core.Models;

namespace Calendar.Core.Ics;

/// <summary>ローカルカレンダーの保存とエクスポートに使う ICS 出力。</summary>
public static class IcsWriter
{
    private const string ProdId = "-//Calendar//Local ICS Viewer//JA";

    /// <summary>
    /// 通知をアプリで決めた予定の目印（<see cref="CalendarEvent.AlarmsEdited"/>）。
    /// 「通知しない」と決めた予定と、取り込んだだけで通知の無い予定を、マスタの中で区別するための独自項目。
    /// </summary>
    internal const string AlarmsEditedProperty = "X-CALENDAR-ALARMS-EDITED";

    public static string Write(IEnumerable<CalendarEvent> events, string? calendarName = null)
    {
        ArgumentNullException.ThrowIfNull(events);

        var sb = new StringBuilder();
        AppendLine(sb, "BEGIN", null, "VCALENDAR");
        AppendLine(sb, "VERSION", null, "2.0");
        AppendLine(sb, "PRODID", null, ProdId);
        AppendLine(sb, "CALSCALE", null, "GREGORIAN");
        if (!string.IsNullOrWhiteSpace(calendarName))
        {
            AppendLine(sb, "X-WR-CALNAME", null, IcsContentLine.Escape(calendarName));
        }

        foreach (var e in events)
        {
            WriteEvent(sb, e);
        }

        AppendLine(sb, "END", null, "VCALENDAR");
        return sb.ToString();
    }

    private static void WriteEvent(StringBuilder sb, CalendarEvent e)
    {
        AppendLine(sb, "BEGIN", null, "VEVENT");
        AppendLine(sb, "UID", null, e.Uid);
        AppendLine(sb, "DTSTAMP", null,
            (e.DtStamp ?? CalDateTime.FromUtc(DateTime.UtcNow)).ToIcsValue());
        AppendLine(sb, "DTSTART", DateParameters(e.Start), e.Start.ToIcsValue());
        AppendLine(sb, "DTEND", DateParameters(e.End), e.End.ToIcsValue());

        if (!string.IsNullOrEmpty(e.Summary))
        {
            AppendLine(sb, "SUMMARY", null, IcsContentLine.Escape(e.Summary));
        }

        if (!string.IsNullOrEmpty(e.Description))
        {
            AppendLine(sb, "DESCRIPTION", null, IcsContentLine.Escape(e.Description));
        }

        if (!string.IsNullOrEmpty(e.Location))
        {
            AppendLine(sb, "LOCATION", null, IcsContentLine.Escape(e.Location));
        }

        if (e.Categories.Count > 0)
        {
            AppendLine(sb, "CATEGORIES", null,
                string.Join(',', e.Categories.Select(IcsContentLine.Escape)));
        }

        if (e.Rule?.Raw is { Length: > 0 } rrule)
        {
            AppendLine(sb, "RRULE", null, rrule);
        }

        if (e.ExDates.Count > 0)
        {
            AppendLine(sb, "EXDATE", DateParameters(e.ExDates[0]),
                string.Join(',', e.ExDates.Select(d => d.ToIcsValue())));
        }

        if (e.RecurrenceId is { } rid)
        {
            AppendLine(sb, "RECURRENCE-ID", DateParameters(rid), rid.ToIcsValue());
        }

        if (e.Sequence > 0)
        {
            AppendLine(sb, "SEQUENCE", null, e.Sequence.ToString(CultureInfo.InvariantCulture));
        }

        if (e.LastModified is { } lm)
        {
            AppendLine(sb, "LAST-MODIFIED", null, lm.ToIcsValue());
        }

        if (!string.IsNullOrEmpty(e.Status))
        {
            AppendLine(sb, "STATUS", null, e.Status);
        }

        if (!string.IsNullOrEmpty(e.Organizer))
        {
            AppendLine(sb, "ORGANIZER", null, e.Organizer);
        }

        foreach (var a in e.Attendees)
        {
            AppendLine(sb, "ATTENDEE", null, a);
        }

        if (e.AlarmsEdited)
        {
            AppendLine(sb, AlarmsEditedProperty, null, "TRUE");
        }

        foreach (var alarm in e.Alarms)
        {
            AppendLine(sb, "BEGIN", null, "VALARM");
            AppendLine(sb, "ACTION", null, "DISPLAY");
            AppendLine(sb, "DESCRIPTION", null, IcsContentLine.Escape(string.IsNullOrEmpty(e.Summary) ? "通知" : e.Summary));
            if (alarm.At is { } at)
            {
                AppendLine(sb, "TRIGGER", at.Kind == CalDateTimeKind.Zoned
                    ? $"VALUE=DATE-TIME;TZID={at.TzId}" : "VALUE=DATE-TIME", at.ToIcsValue());
            }
            else
            {
                AppendLine(sb, "TRIGGER", alarm.FromEnd ? "RELATED=END" : null, EventAlarm.FormatDuration(alarm.Offset));
            }

            AppendLine(sb, "END", null, "VALARM");
        }

        AppendLine(sb, "END", null, "VEVENT");
    }

    private static string? DateParameters(CalDateTime value) => value.Kind switch
    {
        CalDateTimeKind.Date => "VALUE=DATE",
        CalDateTimeKind.Zoned => $"TZID={value.TzId}",
        _ => null,
    };

    private static void AppendLine(StringBuilder sb, string name, string? parameters, string value)
    {
        var line = parameters is null ? $"{name}:{value}" : $"{name};{parameters}:{value}";
        Fold(sb, line);
    }

    /// <summary>RFC 5545 §3.1 の 75 オクテット折り返し。</summary>
    private static void Fold(StringBuilder sb, string line)
    {
        const int limit = 73;
        if (line.Length <= limit)
        {
            sb.Append(line).Append("\r\n");
            return;
        }

        sb.Append(line, 0, limit).Append("\r\n");
        var index = limit;
        while (index < line.Length)
        {
            var take = Math.Min(limit - 1, line.Length - index);
            sb.Append(' ').Append(line, index, take).Append("\r\n");
            index += take;
        }
    }
}
