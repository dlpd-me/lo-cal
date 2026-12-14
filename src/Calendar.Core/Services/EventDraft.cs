using Calendar.Core.Ics;
using Calendar.Core.Models;

namespace Calendar.Core.Services;

/// <summary>
/// 予定の追加・修正で編集する内容。画面の入力欄と 1 対 1 に対応し、
/// 入力の検証と <see cref="CalendarEvent"/> への変換をここで行う（UI からは呼ぶだけ）。
///
/// 日時はローカルの壁時計時刻で持つ。終日予定の <see cref="End"/> は**最終日（その日を含む）**で、
/// ICS の DTEND（翌日・排他）への換算は <see cref="ToEvent"/> が行う。
/// </summary>
public sealed class EventDraft
{
    /// <summary>新規予定の既定の長さ。</summary>
    public static readonly TimeSpan DefaultDuration = TimeSpan.FromHours(1);

    /// <summary>時刻の指定が無い新規予定の開始時刻。</summary>
    public const int DefaultStartHour = 9;

    public string SourceId { get; set; } = string.Empty;

    public string Summary { get; set; } = string.Empty;

    public string Location { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public bool IsAllDay { get; set; }

    public DateTime Start { get; set; }

    public DateTime End { get; set; }

    /// <summary>修正元の予定。null なら新規。</summary>
    public CalendarEvent? Original { get; init; }

    public bool IsNew => Original is null;

    /// <summary>繰り返し予定のマスタを修正する（シリーズ全体が対象になる）か。</summary>
    public bool IsSeries => Original is { Rule: not null, RecurrenceId: null };

    /// <summary>新規予定の既定値。時刻の指定が無ければ <see cref="DefaultStartHour"/> 時から 1 時間。</summary>
    public static EventDraft ForNew(string sourceId, DateOnly date, int? hour = null, bool allDay = false)
    {
        var start = date.ToDateTime(new TimeOnly(Math.Clamp(hour ?? DefaultStartHour, 0, 23), 0));
        return new EventDraft
        {
            SourceId = sourceId,
            IsAllDay = allDay,
            Start = allDay ? date.ToDateTime(TimeOnly.MinValue) : start,
            End = allDay ? date.ToDateTime(TimeOnly.MinValue) : start + DefaultDuration,
        };
    }

    /// <summary>既存の予定を編集用に読み込む。日時はローカル時刻へ変換する。</summary>
    public static EventDraft FromEvent(CalendarEvent e, TimeZoneResolver timeZones)
    {
        ArgumentNullException.ThrowIfNull(e);
        ArgumentNullException.ThrowIfNull(timeZones);

        DateTime start;
        DateTime end;
        if (e.IsAllDay)
        {
            start = e.Start.Value.Date;
            // DTEND は排他。最終日へ戻す（1 日だけの予定なら開始日と同じ）。
            end = e.End.Value.Date > start ? e.End.Value.Date.AddDays(-1) : start;
        }
        else
        {
            start = timeZones.ToLocal(e.Start).DateTime;
            end = timeZones.ToLocal(e.End).DateTime;
        }

        return new EventDraft
        {
            Original = e,
            SourceId = e.SourceId,
            Summary = e.Summary,
            Location = e.Location,
            Description = e.Description,
            IsAllDay = e.IsAllDay,
            Start = start,
            End = end < start ? start : end,
        };
    }

    /// <summary>入力の誤り。問題が無ければ null。</summary>
    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(SourceId))
        {
            return "カレンダーを選んでください。";
        }

        if (string.IsNullOrWhiteSpace(Summary))
        {
            return "件名を入力してください。";
        }

        if (IsAllDay ? End.Date < Start.Date : End < Start)
        {
            return "終了は開始より後にしてください。";
        }

        return null;
    }

    /// <summary>
    /// 保存する予定へ変換する。
    ///
    /// - 新規: UID を採番し、日時はフローティング（ローカル時刻）で持つ
    /// - 修正: UID・繰り返し・例外日・カテゴリなど画面で扱わない項目は引き継ぐ。
    ///   SEQUENCE を 1 上げ、LAST-MODIFIED を付け直す（取り込み時の世代判定で古い情報に戻されないため）。
    ///   日時を変えていなければ元の表現（UTC・TZID 付き）をそのまま保つ
    /// </summary>
    public CalendarEvent ToEvent(TimeZoneResolver timeZones, DateTime? utcNow = null)
    {
        ArgumentNullException.ThrowIfNull(timeZones);
        if (Validate() is { } error)
        {
            throw new InvalidOperationException(error);
        }

        // ICS の日時は秒までしか持てないため、端数を落としておく（書き出し前後で値が変わらないように）。
        var t = utcNow ?? DateTime.UtcNow;
        var now = CalDateTime.FromUtc(new DateTime(t.Year, t.Month, t.Day, t.Hour, t.Minute, t.Second, DateTimeKind.Utc));

        CalDateTime start;
        CalDateTime end;
        if (IsAllDay)
        {
            start = CalDateTime.FromDate(Start.Date);
            end = CalDateTime.FromDate(End.Date.AddDays(1));
        }
        else
        {
            start = KeepOrConvert(Start, Original is { IsAllDay: false } o ? o.Start : null, timeZones);
            end = KeepOrConvert(End, Original is { IsAllDay: false } p ? p.End : null, timeZones);
        }

        var summary = Summary.Trim();
        var location = Location.Trim();
        var description = Description.TrimEnd();

        if (Original is not { } original)
        {
            return new CalendarEvent
            {
                Uid = $"{Guid.NewGuid():n}@calendar.local",
                Summary = summary,
                Location = location,
                Description = description,
                Start = start,
                End = end,
                DtStamp = now,
                LastModified = now,
                SourceId = SourceId,
            };
        }

        return new CalendarEvent
        {
            Uid = original.Uid,
            RecurrenceId = original.RecurrenceId,
            Summary = summary,
            Location = location,
            Description = description,
            Start = start,
            End = end,
            Rule = original.Rule,
            ExDates = original.ExDates,
            Sequence = original.Sequence + 1,
            LastModified = now,
            DtStamp = now,
            Categories = original.Categories,
            Status = original.Status,
            Organizer = original.Organizer,
            Attendees = original.Attendees,
            SourceId = SourceId,
        };
    }

    /// <summary>
    /// 編集後のローカル時刻を ICS 日時へ戻す。元と同じ瞬間なら元の表現を保ち、
    /// 変わっていれば元と同じ種類（UTC / TZID 付き / フローティング）で表す。
    /// </summary>
    private static CalDateTime KeepOrConvert(DateTime local, CalDateTime? original, TimeZoneResolver timeZones)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        if (original is not { } o)
        {
            return CalDateTime.FromFloating(local);
        }

        if (timeZones.ToLocal(o).DateTime == local)
        {
            return o;
        }

        var offset = timeZones.LocalTimeZone.GetUtcOffset(local);
        var instant = new DateTimeOffset(local, offset);
        switch (o.Kind)
        {
            case CalDateTimeKind.Utc:
                return CalDateTime.FromUtc(DateTime.SpecifyKind(instant.UtcDateTime, DateTimeKind.Utc));

            case CalDateTimeKind.Zoned when timeZones.Resolve(o.TzId) is { } zone:
                var wall = TimeZoneInfo.ConvertTime(instant, zone).DateTime;
                return CalDateTime.FromZoned(DateTime.SpecifyKind(wall, DateTimeKind.Unspecified), o.TzId!);

            default:
                return CalDateTime.FromFloating(local);
        }
    }
}
