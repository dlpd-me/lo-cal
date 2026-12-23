using System.Globalization;
using System.Text;
using Calendar.Core.Models;

namespace Calendar.Core.Ics;

public sealed class IcsParseException : Exception
{
    public IcsParseException(string message) : base(message)
    {
    }

    public IcsParseException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>解析結果。</summary>
public sealed class IcsDocument
{
    public IReadOnlyList<CalendarEvent> Events { get; init; } = Array.Empty<CalendarEvent>();

    /// <summary>VTIMEZONE から得た TZID → 標準時オフセット。TZID 解決の保険に使う。</summary>
    public IReadOnlyDictionary<string, TimeSpan> TimeZoneOffsets { get; init; } =
        new Dictionary<string, TimeSpan>(StringComparer.OrdinalIgnoreCase);

    /// <summary>解析は継続したが問題があった箇所。</summary>
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();

    public string? CalendarName { get; init; }
}

/// <summary>VCALENDAR の構文解析。未知のコンポーネント・プロパティは読み飛ばす。</summary>
public static class IcsParser
{
    public static IcsDocument Parse(string text, string sourceId = "")
    {
        using var reader = new StringReader(text);
        return Parse(reader, sourceId);
    }

    public static IcsDocument Parse(TextReader reader, string sourceId = "")
    {
        ArgumentNullException.ThrowIfNull(reader);

        var events = new List<CalendarEvent>();
        var tzOffsets = new Dictionary<string, TimeSpan>(StringComparer.OrdinalIgnoreCase);
        var warnings = new List<string>();
        string? calendarName = null;

        var sawCalendarBegin = false;
        var sawCalendarEnd = false;
        var anyLine = false;

        EventBuilder? current = null;
        var inAlarm = false;
        var tzStack = new Stack<TimeZoneBuilder>();
        var skipDepth = 0;

        foreach (var line in IcsContentLineReader.Read(reader))
        {
            anyLine = true;

            if (line.Name == "BEGIN")
            {
                var component = line.Value.Trim().ToUpperInvariant();
                if (skipDepth > 0)
                {
                    skipDepth++;
                    continue;
                }

                switch (component)
                {
                    case "VCALENDAR":
                        sawCalendarBegin = true;
                        break;
                    case "VEVENT":
                        current = new EventBuilder();
                        break;
                    case "VTIMEZONE":
                        tzStack.Push(new TimeZoneBuilder());
                        break;
                    case "STANDARD":
                    case "DAYLIGHT":
                        if (tzStack.Count > 0)
                        {
                            tzStack.Peek().BeginSection(component == "STANDARD");
                        }

                        break;
                    case "VALARM" when current is not null:
                        inAlarm = true;
                        current.BeginAlarm();
                        break;
                    default:
                        // VTODO / VJOURNAL など: 対応する END まで読み飛ばす。
                        skipDepth = 1;
                        break;
                }

                continue;
            }

            if (line.Name == "END")
            {
                var component = line.Value.Trim().ToUpperInvariant();
                if (skipDepth > 0)
                {
                    skipDepth--;
                    continue;
                }

                switch (component)
                {
                    case "VCALENDAR":
                        sawCalendarEnd = true;
                        break;
                    case "VEVENT":
                        inAlarm = false;
                        if (current is not null)
                        {
                            var built = current.Build(sourceId, warnings);
                            if (built is not null)
                            {
                                events.Add(built);
                            }

                            current = null;
                        }

                        break;
                    case "VALARM":
                        inAlarm = false;
                        current?.EndAlarm();
                        break;
                    case "VTIMEZONE":
                        if (tzStack.Count > 0)
                        {
                            var tz = tzStack.Pop();
                            if (tz.TzId is not null && tz.Offset.HasValue)
                            {
                                tzOffsets[tz.TzId] = tz.Offset.Value;
                            }
                        }

                        break;
                }

                continue;
            }

            if (skipDepth > 0)
            {
                continue;
            }

            if (current is not null && inAlarm)
            {
                // DESCRIPTION など予定と同じ名前の項目があるため、予定には渡さない。
                current.ApplyAlarm(line, warnings);
                continue;
            }

            if (current is not null)
            {
                current.Apply(line, warnings);
                continue;
            }

            if (tzStack.Count > 0)
            {
                tzStack.Peek().Apply(line);
                continue;
            }

            if (line.Name is "X-WR-CALNAME" or "NAME")
            {
                calendarName = line.TextValue.Trim();
            }
        }

        if (!anyLine)
        {
            throw new IcsParseException("ICS が空です。");
        }

        if (!sawCalendarBegin)
        {
            throw new IcsParseException("BEGIN:VCALENDAR が見つかりません。");
        }

        if (!sawCalendarEnd)
        {
            // 書き込み途中のファイルを掴んだ可能性が高い（要求 6）。
            throw new IcsParseException("END:VCALENDAR が見つかりません。ファイルが不完全な可能性があります。");
        }

        if (current is not null)
        {
            throw new IcsParseException("END:VEVENT が見つかりません。ファイルが不完全な可能性があります。");
        }

        return new IcsDocument
        {
            Events = events,
            TimeZoneOffsets = tzOffsets,
            Warnings = warnings,
            CalendarName = calendarName,
        };
    }

    /// <summary>ISO 8601 の DURATION（<c>P1DT2H30M</c> など）を解釈する。</summary>
    public static bool TryParseDuration(string text, out TimeSpan duration)
    {
        duration = TimeSpan.Zero;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var s = text.Trim();
        var negative = s.StartsWith('-');
        if (negative || s.StartsWith('+'))
        {
            s = s[1..];
        }

        if (s.Length < 2 || char.ToUpperInvariant(s[0]) != 'P')
        {
            return false;
        }

        var total = TimeSpan.Zero;
        var inTime = false;
        var number = new StringBuilder();
        for (var i = 1; i < s.Length; i++)
        {
            var c = s[i];
            if (char.IsDigit(c))
            {
                number.Append(c);
                continue;
            }

            if (char.ToUpperInvariant(c) == 'T')
            {
                inTime = true;
                number.Clear();
                continue;
            }

            if (number.Length == 0 ||
                !int.TryParse(number.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n))
            {
                return false;
            }

            number.Clear();
            switch (char.ToUpperInvariant(c))
            {
                case 'W': total += TimeSpan.FromDays(7 * n); break;
                case 'D': total += TimeSpan.FromDays(n); break;
                case 'H': total += TimeSpan.FromHours(n); break;
                case 'M':
                    total += inTime ? TimeSpan.FromMinutes(n) : TimeSpan.FromDays(30 * n);
                    break;
                case 'S': total += TimeSpan.FromSeconds(n); break;
                default: return false;
            }
        }

        duration = negative ? -total : total;
        return true;
    }

    private sealed class TimeZoneBuilder
    {
        private bool _inStandard;
        private bool _sawStandard;

        public string? TzId { get; private set; }

        public TimeSpan? Offset { get; private set; }

        public void BeginSection(bool standard) => _inStandard = standard;

        public void Apply(IcsContentLine line)
        {
            switch (line.Name)
            {
                case "TZID":
                    TzId = line.TextValue.Trim();
                    break;

                case "TZOFFSETTO":
                    if (TryParseOffset(line.Value, out var offset))
                    {
                        // STANDARD を優先。無ければ最初に見つかったものを使う。
                        if (_inStandard || !_sawStandard)
                        {
                            Offset = offset;
                            _sawStandard |= _inStandard;
                        }
                    }

                    break;
            }
        }

        private static bool TryParseOffset(string value, out TimeSpan offset)
        {
            offset = TimeSpan.Zero;
            var s = value.Trim();
            if (s.Length < 5)
            {
                return false;
            }

            var sign = s[0] == '-' ? -1 : 1;
            if (s[0] is '+' or '-')
            {
                s = s[1..];
            }

            if (!int.TryParse(s[..2], out var hours) || !int.TryParse(s.Substring(2, 2), out var minutes))
            {
                return false;
            }

            var seconds = 0;
            if (s.Length >= 6)
            {
                _ = int.TryParse(s.Substring(4, 2), out seconds);
            }

            offset = new TimeSpan(sign * hours, sign * minutes, sign * seconds);
            return true;
        }
    }

    private sealed class EventBuilder
    {
        private readonly List<CalDateTime> _exDates = new();
        private readonly List<string> _categories = new();
        private readonly List<string> _attendees = new();

        private string? _uid;
        private CalDateTime? _start;
        private CalDateTime? _end;
        private TimeSpan? _duration;
        private string _summary = string.Empty;
        private string _description = string.Empty;
        private string _location = string.Empty;
        private RecurrenceRule? _rule;
        private CalDateTime? _recurrenceId;
        private int _sequence;
        private CalDateTime? _lastModified;
        private CalDateTime? _dtStamp;
        private string? _status;
        private string? _organizer;
        private readonly List<EventAlarm> _alarms = new();
        private bool _alarmsEdited;
        private EventAlarm? _alarm;
        private string _alarmAction = string.Empty;

        public void BeginAlarm()
        {
            _alarm = null;
            _alarmAction = string.Empty;
        }

        public void ApplyAlarm(IcsContentLine line, List<string> warnings)
        {
            switch (line.Name)
            {
                case "ACTION":
                    _alarmAction = line.Value.Trim().ToUpperInvariant();
                    break;

                case "TRIGGER":
                    var parameters = line.Parameters;
                    if (parameters is not null && parameters.TryGetValue("VALUE", out var kind) &&
                        string.Equals(kind, "DATE-TIME", StringComparison.OrdinalIgnoreCase))
                    {
                        _alarm = CalDateTime.TryParse(line.Value, parameters, out var at)
                            ? new EventAlarm(TimeSpan.Zero, At: at) : null;
                    }
                    else if (TryParseDuration(line.Value, out var offset))
                    {
                        _alarm = new EventAlarm(offset, parameters is not null &&
                            parameters.TryGetValue("RELATED", out var related) &&
                            string.Equals(related, "END", StringComparison.OrdinalIgnoreCase));
                    }

                    if (_alarm is null)
                    {
                        warnings.Add($"TRIGGER を解釈できません: {line.Value}");
                    }

                    break;
            }
        }

        /// <summary>画面に出せる通知（DISPLAY・AUDIO、種類の無いもの）だけを残す。メール送信などは扱わない。</summary>
        public void EndAlarm()
        {
            if (_alarm is { } alarm && (_alarmAction is "" or "DISPLAY" or "AUDIO") && !_alarms.Contains(alarm))
            {
                _alarms.Add(alarm);
            }

            _alarm = null;
        }

        public void Apply(IcsContentLine line, List<string> warnings)
        {
            switch (line.Name)
            {
                case "UID":
                    _uid = line.TextValue.Trim();
                    break;

                case "DTSTART":
                    _start = ParseDate(line, warnings);
                    break;

                case "DTEND":
                    _end = ParseDate(line, warnings);
                    break;

                case "DURATION":
                    if (TryParseDuration(line.Value, out var d))
                    {
                        _duration = d;
                    }

                    break;

                case "SUMMARY":
                    _summary = line.TextValue;
                    break;

                case "DESCRIPTION":
                    _description = line.TextValue;
                    break;

                case "LOCATION":
                    _location = line.TextValue;
                    break;

                case "RRULE":
                    if (RecurrenceRule.TryParse(line.Value, out var rule))
                    {
                        _rule = rule;
                    }
                    else
                    {
                        warnings.Add($"RRULE を解釈できません: {line.Value}");
                    }

                    break;

                case "EXDATE":
                    foreach (var raw in line.ValueList)
                    {
                        if (CalDateTime.TryParse(raw, line.Parameters, out var ex))
                        {
                            _exDates.Add(ex);
                        }
                    }

                    break;

                case "RECURRENCE-ID":
                    _recurrenceId = ParseDate(line, warnings);
                    break;

                case "SEQUENCE":
                    if (int.TryParse(line.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var seq))
                    {
                        _sequence = seq;
                    }

                    break;

                case "LAST-MODIFIED":
                    _lastModified = ParseDate(line, warnings);
                    break;

                case "DTSTAMP":
                    _dtStamp = ParseDate(line, warnings);
                    break;

                case "CATEGORIES":
                    foreach (var c in line.ValueList)
                    {
                        var t = IcsContentLine.Unescape(c).Trim();
                        if (t.Length > 0)
                        {
                            _categories.Add(t);
                        }
                    }

                    break;

                case "ATTENDEE":
                    _attendees.Add(line.TextValue.Trim());
                    break;

                case "ORGANIZER":
                    _organizer = line.TextValue.Trim();
                    break;

                case IcsWriter.AlarmsEditedProperty:
                    _alarmsEdited = string.Equals(line.Value.Trim(), "TRUE", StringComparison.OrdinalIgnoreCase);
                    break;

                case "STATUS":
                    _status = line.TextValue.Trim().ToUpperInvariant();
                    break;
            }
        }

        private static CalDateTime? ParseDate(IcsContentLine line, List<string> warnings)
        {
            if (CalDateTime.TryParse(line.Value, line.Parameters, out var value))
            {
                return value;
            }

            warnings.Add($"{line.Name} を解釈できません: {line.Value}");
            return null;
        }

        public CalendarEvent? Build(string sourceId, List<string> warnings)
        {
            if (_start is null)
            {
                warnings.Add($"DTSTART が無い VEVENT を無視しました (UID={_uid ?? "不明"})。");
                return null;
            }

            var start = _start.Value;
            var uid = _uid;
            if (string.IsNullOrWhiteSpace(uid))
            {
                // UID 欠落は破棄せず、内容から安定 ID を合成して取り込む。
                uid = $"generated-{Fnv1a.Compute($"{_summary}|{start.ToIcsValue()}"):x16}@calendar.local";
                warnings.Add($"UID の無い VEVENT に生成 UID を割り当てました: {uid}");
            }

            CalDateTime end;
            if (_end is not null)
            {
                end = _end.Value;
            }
            else if (_duration is not null)
            {
                end = start.WithValue(start.Value + _duration.Value);
            }
            else if (start.IsDate)
            {
                end = start.WithValue(start.Value.AddDays(1));
            }
            else
            {
                end = start;
            }

            if (end.Value < start.Value)
            {
                warnings.Add($"DTEND が DTSTART より前のため補正しました (UID={uid})。");
                end = start;
            }

            return new CalendarEvent
            {
                Uid = uid,
                RecurrenceId = _recurrenceId,
                Summary = _summary,
                Description = _description,
                Location = _location,
                Start = start,
                End = end,
                Rule = _rule,
                ExDates = _exDates,
                Sequence = _sequence,
                LastModified = _lastModified,
                DtStamp = _dtStamp,
                Categories = _categories,
                Status = _status,
                Organizer = _organizer,
                Attendees = _attendees,
                Alarms = _alarms,
                AlarmsEdited = _alarmsEdited,
                SourceId = sourceId,
            };
        }
    }
}

/// <summary>内容変化の検出に使う軽量ハッシュ（FNV-1a 64bit）。</summary>
public static class Fnv1a
{
    public static ulong Compute(string text)
    {
        const ulong offset = 14695981039346656037;
        const ulong prime = 1099511628211;
        var hash = offset;
        foreach (var c in text)
        {
            hash ^= c;
            hash *= prime;
        }

        return hash;
    }

    public static ulong Compute(ReadOnlySpan<byte> bytes)
    {
        const ulong offset = 14695981039346656037;
        const ulong prime = 1099511628211;
        var hash = offset;
        foreach (var b in bytes)
        {
            hash ^= b;
            hash *= prime;
        }

        return hash;
    }
}
