using System.Globalization;

namespace Calendar.Core.Models;

/// <summary>
/// 予定の通知 1 件（ICS の VALARM）。鳴らす時刻は、開始（または終了）からの差か、日時そのもので持つ。
/// 終日予定では、開始日の 0:00 からの差になる（例: 前日 9:00 は -15 時間、当日 9:00 は +9 時間）。
/// </summary>
/// <param name="Offset">基準からの差。負なら前。<paramref name="At"/> があるときは使わない。</param>
/// <param name="FromEnd">終了を基準にするか（<c>TRIGGER;RELATED=END</c>）。</param>
/// <param name="At">鳴らす日時そのもの（<c>TRIGGER;VALUE=DATE-TIME</c>）。購読元の ICS にだけ現れる。</param>
public sealed record EventAlarm(TimeSpan Offset, bool FromEnd = false, CalDateTime? At = null)
{
    /// <summary>開始の何分前か（0 は開始時刻）で作る。</summary>
    public static EventAlarm Before(int minutes) => new(TimeSpan.FromMinutes(-minutes));

    /// <summary>終日予定の「当日・前日 + 時刻」で作る。</summary>
    public static EventAlarm AllDay(bool previousDay, TimeSpan time) =>
        new(time - (previousDay ? TimeSpan.FromDays(1) : TimeSpan.Zero));

    /// <summary>ICS の DURATION の書き方（<c>-PT15M</c>、<c>PT0S</c>、<c>-P1D</c> など）。</summary>
    public static string FormatDuration(TimeSpan value)
    {
        var d = value.Duration();
        var text = (value < TimeSpan.Zero ? "-P" : "P") +
                   (d.Days > 0 ? d.Days.ToString(CultureInfo.InvariantCulture) + "D" : string.Empty);
        if (d.Hours == 0 && d.Minutes == 0 && d.Seconds == 0)
        {
            return d.Days > 0 ? text : "PT0S";
        }

        return text + "T" +
               (d.Hours > 0 ? $"{d.Hours}H" : string.Empty) +
               (d.Minutes > 0 ? $"{d.Minutes}M" : string.Empty) +
               (d.Seconds > 0 ? $"{d.Seconds}S" : string.Empty);
    }

    /// <summary>画面に出す説明（「15 分前」「前日 9:00」など）。</summary>
    public string Describe(bool allDay)
    {
        if (At is { } at)
        {
            return at.Value.ToString("yyyy/M/d H:mm", CultureInfo.InvariantCulture);
        }

        if (allDay && !FromEnd)
        {
            var days = (int)Math.Floor(Offset.TotalDays);
            var time = Offset - TimeSpan.FromDays(days);
            var day = days switch { 0 => "当日", -1 => "前日", < 0 => $"{-days} 日前", _ => $"{days} 日後" };
            return $"{day} {time.Hours}:{time.Minutes:00}";
        }

        var origin = FromEnd ? "終了" : "開始";
        if (Offset == TimeSpan.Zero)
        {
            return origin + "時刻";
        }

        var d = Offset.Duration();
        var length = d.Days > 0 && d == TimeSpan.FromDays(d.Days) ? $"{d.Days} 日"
            : d == TimeSpan.FromHours(Math.Floor(d.TotalHours)) ? $"{(int)d.TotalHours} 時間"
            : d.TotalHours >= 1 ? $"{(int)d.TotalHours} 時間 {d.Minutes} 分"
            : $"{(int)Math.Ceiling(d.TotalMinutes)} 分";
        return (FromEnd ? "終了の " : string.Empty) + length + (Offset < TimeSpan.Zero ? "前" : "後");
    }
}
