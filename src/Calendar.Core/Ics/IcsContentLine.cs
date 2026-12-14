using System.Text;

namespace Calendar.Core.Ics;

/// <summary>RFC 5545 §3.1 のコンテンツ行。<c>NAME;PARAM=VALUE:VALUE</c>。</summary>
public sealed class IcsContentLine
{
    public required string Name { get; init; }

    public required string Value { get; init; }

    public IReadOnlyDictionary<string, string> Parameters { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>TEXT 型のエスケープを解除した値。</summary>
    public string TextValue => Unescape(Value);

    /// <summary>カンマ区切りの複数値（EXDATE / CATEGORIES など）。エスケープされたカンマは分割しない。</summary>
    public IReadOnlyList<string> ValueList => SplitValues(Value);

    public static string Unescape(string value)
    {
        if (value.IndexOf('\\') < 0)
        {
            return value;
        }

        var sb = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (c != '\\' || i == value.Length - 1)
            {
                sb.Append(c);
                continue;
            }

            var next = value[++i];
            sb.Append(next switch
            {
                'n' or 'N' => "\n",
                't' => "\t",
                '\\' => "\\",
                ',' => ",",
                ';' => ";",
                _ => next.ToString(),
            });
        }

        return sb.ToString();
    }

    public static string Escape(string value) => value
        .Replace("\\", "\\\\")
        .Replace(";", "\\;")
        .Replace(",", "\\,")
        .Replace("\r\n", "\\n")
        .Replace("\n", "\\n")
        .Replace("\r", "\\n");

    private static List<string> SplitValues(string value)
    {
        var result = new List<string>();
        var sb = new StringBuilder();
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (c == '\\' && i < value.Length - 1)
            {
                sb.Append(c).Append(value[++i]);
                continue;
            }

            if (c == ',')
            {
                result.Add(sb.ToString());
                sb.Clear();
                continue;
            }

            sb.Append(c);
        }

        result.Add(sb.ToString());
        return result;
    }
}

/// <summary>行連結（unfolding）とコンテンツ行の分解を行う字句解析器。</summary>
public static class IcsContentLineReader
{
    public static IEnumerable<IcsContentLine> Read(TextReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        var buffer = new StringBuilder();
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (line.Length > 0 && (line[0] == ' ' || line[0] == '\t'))
            {
                // 継続行: 先頭 1 文字を除いて連結する。
                buffer.Append(line, 1, line.Length - 1);
                continue;
            }

            if (buffer.Length > 0)
            {
                var parsed = ParseLine(buffer.ToString());
                if (parsed is not null)
                {
                    yield return parsed;
                }

                buffer.Clear();
            }

            buffer.Append(line);
        }

        if (buffer.Length > 0)
        {
            var parsed = ParseLine(buffer.ToString());
            if (parsed is not null)
            {
                yield return parsed;
            }
        }
    }

    public static IEnumerable<IcsContentLine> Read(string text)
    {
        using var reader = new StringReader(text);
        foreach (var line in Read(reader))
        {
            yield return line;
        }
    }

    internal static IcsContentLine? ParseLine(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var inQuotes = false;
        var colon = -1;
        for (var i = 0; i < raw.Length; i++)
        {
            var c = raw[i];
            if (c == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (c == ':' && !inQuotes)
            {
                colon = i;
                break;
            }
        }

        if (colon < 0)
        {
            return null;
        }

        var head = raw[..colon];
        var value = raw[(colon + 1)..];

        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var segments = SplitOutsideQuotes(head, ';');
        var name = segments.Count > 0 ? segments[0].Trim().ToUpperInvariant() : string.Empty;
        if (name.Length == 0)
        {
            return null;
        }

        for (var i = 1; i < segments.Count; i++)
        {
            var seg = segments[i];
            var eq = seg.IndexOf('=');
            if (eq <= 0)
            {
                continue;
            }

            var key = seg[..eq].Trim().ToUpperInvariant();
            var pv = seg[(eq + 1)..].Trim();
            if (pv.Length >= 2 && pv[0] == '"' && pv[^1] == '"')
            {
                pv = pv[1..^1];
            }

            parameters[key] = pv;
        }

        return new IcsContentLine { Name = name, Value = value, Parameters = parameters };
    }

    private static List<string> SplitOutsideQuotes(string text, char delimiter)
    {
        var result = new List<string>();
        var sb = new StringBuilder();
        var inQuotes = false;
        foreach (var c in text)
        {
            if (c == '"')
            {
                inQuotes = !inQuotes;
                sb.Append(c);
                continue;
            }

            if (c == delimiter && !inQuotes)
            {
                result.Add(sb.ToString());
                sb.Clear();
                continue;
            }

            sb.Append(c);
        }

        result.Add(sb.ToString());
        return result;
    }
}
