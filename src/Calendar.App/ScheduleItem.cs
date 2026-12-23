using Calendar.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Calendar.App;

/// <summary>右ペインのスケジュール 1 行（日時 / タイトル / 場所 の 3 段表示）。</summary>
public sealed class ScheduleItem
{
    public required EventOccurrence Occurrence { get; init; }

    public required string TimeText { get; init; }

    public string Summary => string.IsNullOrWhiteSpace(Occurrence.Summary) ? "(タイトルなし)" : Occurrence.Summary;

    public string Location => Occurrence.Location;

    public Visibility LocationVisibility =>
        string.IsNullOrWhiteSpace(Location) ? Visibility.Collapsed : Visibility.Visible;

    public required Brush ColorBrush { get; init; }

    /// <summary>通知のベルの印（Segoe Fluent Icons の Ringer）。</summary>
    public const string BellGlyph = "\uEA8F";

    /// <summary>通知の説明（「15 分前、開始時刻」など）。通知が無ければ空。</summary>
    public string AlarmText { get; init; } = string.Empty;

    public string AlarmToolTip => $"通知: {AlarmText}";

    public Visibility AlarmVisibility => AlarmText.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

    public string Uid => Occurrence.Uid;

    public string SourceId => Occurrence.SourceId;

    public static string FormatTime(EventOccurrence occurrence)
    {
        if (occurrence.IsAllDay)
        {
            var days = (occurrence.End.Date - occurrence.Start.Date).Days;
            return days > 1
                ? $"終日  {occurrence.Start:M/d} - {occurrence.End.AddDays(-1):M/d}"
                : "終日";
        }

        if (occurrence.Start.Date == occurrence.End.Date)
        {
            return occurrence.End == occurrence.Start
                ? occurrence.Start.ToString("HH:mm")
                : $"{occurrence.Start:HH:mm} - {occurrence.End:HH:mm}";
        }

        return $"{occurrence.Start:M/d HH:mm} - {occurrence.End:M/d HH:mm}";
    }
}
