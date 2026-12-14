using System.Globalization;

namespace Calendar.Core.Models;

/// <summary>ICS 日時の種別。RFC 5545 §3.3.4 / §3.3.5。</summary>
public enum CalDateTimeKind
{
    /// <summary>VALUE=DATE（終日）。</summary>
    Date,
    /// <summary>タイムゾーン指定のない浮動時刻。ローカル時刻として扱う。</summary>
    Floating,
    /// <summary>末尾 Z の UTC 時刻。</summary>
    Utc,
    /// <summary>TZID 付き時刻。</summary>
    Zoned,
}

/// <summary>
/// ICS の日時値。種別（終日 / 浮動 / UTC / TZID 付き）を保持し、
/// 表示時にのみローカル時刻へ変換する。要求 2.8 のずれを防ぐための型。
/// </summary>
public readonly struct CalDateTime : IEquatable<CalDateTime>, IComparable<CalDateTime>
{
    /// <summary>種別に応じた壁時計値（Utc の場合のみ UTC 時刻）。</summary>
    public DateTime Value { get; }

    public CalDateTimeKind Kind { get; }

    /// <summary>Zoned の場合の TZID。</summary>
    public string? TzId { get; }

    public CalDateTime(DateTime value, CalDateTimeKind kind, string? tzId = null)
    {
        Value = DateTime.SpecifyKind(value, DateTimeKind.Unspecified);
        Kind = kind;
        TzId = kind == CalDateTimeKind.Zoned ? tzId : null;
    }

    public static CalDateTime FromDate(DateTime date) => new(date.Date, CalDateTimeKind.Date);

    public static CalDateTime FromUtc(DateTime utc) => new(utc, CalDateTimeKind.Utc);

    public static CalDateTime FromFloating(DateTime local) => new(local, CalDateTimeKind.Floating);

    public static CalDateTime FromZoned(DateTime wall, string tzId) => new(wall, CalDateTimeKind.Zoned, tzId);

    public bool IsDate => Kind == CalDateTimeKind.Date;

    /// <summary>同じ種別・TZID のまま壁時計値だけ差し替える（繰り返し展開用）。</summary>
    public CalDateTime WithValue(DateTime value) => new(value, Kind, TzId);

    /// <summary>
    /// ICS のプロパティ値とパラメータから日時を解釈する。
    /// </summary>
    public static CalDateTime Parse(string value, IReadOnlyDictionary<string, string>? parameters)
    {
        ArgumentNullException.ThrowIfNull(value);
        value = value.Trim();

        string? tzId = null;
        var isDateValue = false;
        if (parameters is not null)
        {
            if (parameters.TryGetValue("TZID", out var tz) && !string.IsNullOrWhiteSpace(tz))
            {
                tzId = tz.Trim();
            }

            if (parameters.TryGetValue("VALUE", out var v) &&
                string.Equals(v, "DATE", StringComparison.OrdinalIgnoreCase))
            {
                isDateValue = true;
            }
        }

        if (isDateValue || (value.Length == 8 && !value.Contains('T')))
        {
            var d = ParseExact(value, "yyyyMMdd");
            return FromDate(d);
        }

        if (value.EndsWith("Z", StringComparison.OrdinalIgnoreCase))
        {
            var u = ParseExact(value[..^1], "yyyyMMdd'T'HHmmss");
            return FromUtc(u);
        }

        var wall = ParseExact(value, "yyyyMMdd'T'HHmmss");
        return tzId is null ? FromFloating(wall) : FromZoned(wall, tzId);
    }

    public static bool TryParse(string value, IReadOnlyDictionary<string, string>? parameters, out CalDateTime result)
    {
        try
        {
            result = Parse(value, parameters);
            return true;
        }
        catch (FormatException)
        {
            result = default;
            return false;
        }
    }

    private static DateTime ParseExact(string value, string format)
    {
        if (!DateTime.TryParseExact(value, format, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var parsed))
        {
            // 秒欠落などの緩い表記も救済する。
            if (!DateTime.TryParse(value, CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out parsed))
            {
                throw new FormatException($"日時として解釈できません: '{value}'");
            }
        }

        return DateTime.SpecifyKind(parsed, DateTimeKind.Unspecified);
    }

    /// <summary>ICS のプロパティ値へ書き戻す。</summary>
    public string ToIcsValue() => Kind switch
    {
        CalDateTimeKind.Date => Value.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
        CalDateTimeKind.Utc => Value.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture),
        _ => Value.ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture),
    };

    public bool Equals(CalDateTime other) =>
        Value == other.Value && Kind == other.Kind &&
        string.Equals(TzId, other.TzId, StringComparison.OrdinalIgnoreCase);

    public override bool Equals(object? obj) => obj is CalDateTime other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Value, (int)Kind);

    public int CompareTo(CalDateTime other) => Value.CompareTo(other.Value);

    public override string ToString() => $"{ToIcsValue()}{(TzId is null ? string.Empty : $" [{TzId}]")}";
}
