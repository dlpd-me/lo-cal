using System.Globalization;
using System.Text;
using Calendar.Core.Models;

namespace Calendar.Core.Services;

/// <summary>
/// 祝日 CSV の取り込み。内閣府形式（Shift_JIS / <c>国民の祝日・休日月日,国民の祝日・休日名称</c>）と
/// 汎用形式（<c>date,name</c>）の双方に対応する。
/// </summary>
public static class HolidayCsvImporter
{
    private static readonly string[] DateFormats =
    {
        "yyyy/M/d", "yyyy/MM/dd", "yyyy-M-d", "yyyy-MM-dd", "yyyyMMdd", "yyyy年M月d日",
    };

    private static bool _encodingRegistered;

    public static IReadOnlyList<CalendarEvent> ImportFile(string path, string sourceId)
    {
        var bytes = File.ReadAllBytes(path);
        return Import(DecodeText(bytes), sourceId);
    }

    public static IReadOnlyList<CalendarEvent> Import(string csv, string sourceId)
    {
        ArgumentNullException.ThrowIfNull(csv);

        var events = new List<CalendarEvent>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        using var reader = new StringReader(csv);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var fields = SplitCsvLine(line);
            if (fields.Count < 2)
            {
                continue;
            }

            var dateText = fields[0].Trim().Trim('"');
            var name = fields[1].Trim().Trim('"');
            if (!TryParseDate(dateText, out var date) || name.Length == 0)
            {
                // ヘッダ行や不正行は読み飛ばす。
                continue;
            }

            var uid = $"holiday-{date:yyyyMMdd}@calendar.local";
            if (!seen.Add(uid))
            {
                continue;
            }

            events.Add(new CalendarEvent
            {
                Uid = uid,
                Summary = name,
                Start = CalDateTime.FromDate(date),
                End = CalDateTime.FromDate(date.AddDays(1)),
                Categories = new[] { "祝日" },
                DtStamp = CalDateTime.FromUtc(DateTime.UtcNow),
                SourceId = sourceId,
            });
        }

        return events;
    }

    internal static bool TryParseDate(string text, out DateTime date)
    {
        if (DateTime.TryParseExact(text, DateFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out date))
        {
            date = date.Date;
            return true;
        }

        if (DateTime.TryParse(text, CultureInfo.GetCultureInfo("ja-JP"), DateTimeStyles.None, out date))
        {
            date = date.Date;
            return true;
        }

        return false;
    }

    internal static List<string> SplitCsvLine(string line)
    {
        var fields = new List<string>();
        var sb = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                {
                    sb.Append('"');
                    i++;
                    continue;
                }

                inQuotes = !inQuotes;
                continue;
            }

            if (c == ',' && !inQuotes)
            {
                fields.Add(sb.ToString());
                sb.Clear();
                continue;
            }

            sb.Append(c);
        }

        fields.Add(sb.ToString());
        return fields;
    }

    /// <summary>BOM → Shift_JIS → UTF-8 の順に判定する。</summary>
    internal static string DecodeText(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        }

        if (IsValidUtf8(bytes))
        {
            return Encoding.UTF8.GetString(bytes);
        }

        EnsureEncodingProvider();
        try
        {
            return Encoding.GetEncoding(932).GetString(bytes);
        }
        catch (ArgumentException)
        {
            return Encoding.UTF8.GetString(bytes);
        }
    }

    private static void EnsureEncodingProvider()
    {
        if (_encodingRegistered)
        {
            return;
        }

        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        _encodingRegistered = true;
    }

    private static bool IsValidUtf8(byte[] bytes)
    {
        try
        {
            _ = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }
}
