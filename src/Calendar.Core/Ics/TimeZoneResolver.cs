using System.Collections.Concurrent;
using Calendar.Core.Models;

namespace Calendar.Core.Ics;

/// <summary>
/// TZID をローカル TimeZoneInfo へ解決し、<see cref="CalDateTime"/> をローカル時刻へ変換する。
/// 解決順: システム ID → IANA→Windows 変換 → VTIMEZONE の固定オフセット → ローカル TZ。
/// </summary>
public sealed class TimeZoneResolver
{
    private readonly ConcurrentDictionary<string, TimeZoneInfo?> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, TimeSpan> _fallbackOffsets = new(StringComparer.OrdinalIgnoreCase);
    private readonly TimeZoneInfo _local;

    public TimeZoneResolver(TimeZoneInfo? localTimeZone = null)
    {
        _local = localTimeZone ?? TimeZoneInfo.Local;
    }

    /// <summary>表示に使うローカルタイムゾーン。</summary>
    public TimeZoneInfo LocalTimeZone => _local;

    /// <summary>解決できなかった TZID（UI での警告表示用）。</summary>
    public IReadOnlyCollection<string> UnresolvedTimeZoneIds =>
        _cache.Where(p => p.Value is null).Select(p => p.Key).ToArray();

    /// <summary>VTIMEZONE から得た固定オフセットを登録する（システムで解決できない TZID の保険）。</summary>
    public void RegisterFallbackOffset(string tzId, TimeSpan offset)
    {
        if (string.IsNullOrWhiteSpace(tzId))
        {
            return;
        }

        _fallbackOffsets[tzId.Trim()] = offset;
    }

    public TimeZoneInfo? Resolve(string? tzId)
    {
        if (string.IsNullOrWhiteSpace(tzId))
        {
            return null;
        }

        return _cache.GetOrAdd(tzId.Trim(), Lookup);
    }

    private static TimeZoneInfo? Lookup(string tzId)
    {
        // "/freeassociation.sourceforge.net/Asia/Tokyo" のような TZID も救済する。
        var candidates = new List<string> { tzId };
        var slash = tzId.LastIndexOf('/');
        if (slash > 0)
        {
            var secondLast = tzId.LastIndexOf('/', slash - 1);
            if (secondLast >= 0)
            {
                candidates.Add(tzId[(secondLast + 1)..]);
            }
        }

        foreach (var candidate in candidates)
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(candidate);
            }
            catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                // 次の候補へ。
            }

            if (TimeZoneInfo.TryConvertIanaIdToWindowsId(candidate, out var windowsId))
            {
                try
                {
                    return TimeZoneInfo.FindSystemTimeZoneById(windowsId);
                }
                catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
                {
                    // 次の候補へ。
                }
            }
        }

        return null;
    }

    /// <summary>ICS 日時をローカルの <see cref="DateTimeOffset"/> へ変換する。</summary>
    public DateTimeOffset ToLocal(CalDateTime value)
    {
        switch (value.Kind)
        {
            case CalDateTimeKind.Date:
            case CalDateTimeKind.Floating:
                return ToLocalWallClock(value.Value);

            case CalDateTimeKind.Utc:
                var utc = new DateTimeOffset(DateTime.SpecifyKind(value.Value, DateTimeKind.Utc));
                return TimeZoneInfo.ConvertTime(utc, _local);

            case CalDateTimeKind.Zoned:
                var zone = Resolve(value.TzId);
                if (zone is not null)
                {
                    var offset = zone.GetUtcOffset(value.Value);
                    return TimeZoneInfo.ConvertTime(new DateTimeOffset(value.Value, offset), _local);
                }

                if (value.TzId is not null && _fallbackOffsets.TryGetValue(value.TzId, out var fixedOffset))
                {
                    return TimeZoneInfo.ConvertTime(new DateTimeOffset(value.Value, fixedOffset), _local);
                }

                // 解決不能: ローカル時刻として表示を継続する（要求 8 のフォールバック）。
                return ToLocalWallClock(value.Value);

            default:
                return ToLocalWallClock(value.Value);
        }
    }

    private DateTimeOffset ToLocalWallClock(DateTime wall)
    {
        var unspecified = DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
        if (_local.IsInvalidTime(unspecified))
        {
            // 夏時間の飛び時刻。1 時間進めて有効値にする。
            unspecified = unspecified.AddHours(1);
        }

        return new DateTimeOffset(unspecified, _local.GetUtcOffset(unspecified));
    }
}
