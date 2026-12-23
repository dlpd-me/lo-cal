namespace Calendar.Core.Models;

/// <summary>VEVENT 1 件。マスタ（RRULE を持ちうる）と例外回（RECURRENCE-ID 付き）の両方を表す。</summary>
public sealed class CalendarEvent
{
    public required string Uid { get; init; }

    /// <summary>RECURRENCE-ID。null ならマスタ。</summary>
    public CalDateTime? RecurrenceId { get; init; }

    public string Summary { get; init; } = string.Empty;

    public string Description { get; init; } = string.Empty;

    public string Location { get; init; } = string.Empty;

    public required CalDateTime Start { get; init; }

    public required CalDateTime End { get; init; }

    public bool IsAllDay => Start.IsDate;

    public RecurrenceRule? Rule { get; init; }

    public IReadOnlyList<CalDateTime> ExDates { get; init; } = Array.Empty<CalDateTime>();

    public int Sequence { get; init; }

    public CalDateTime? LastModified { get; init; }

    public CalDateTime? DtStamp { get; init; }

    public IReadOnlyList<string> Categories { get; init; } = Array.Empty<string>();

    public string? Status { get; init; }

    public string? Organizer { get; init; }

    public IReadOnlyList<string> Attendees { get; init; } = Array.Empty<string>();

    /// <summary>通知（VALARM）。実際に鳴らすものは <c>AlarmPlanner.Effective</c> で決まる。</summary>
    public IReadOnlyList<EventAlarm> Alarms { get; init; } = Array.Empty<EventAlarm>();

    /// <summary>
    /// 通知をアプリで決めた予定か。true なら <see cref="Alarms"/> をそのまま使い（空なら鳴らさない）、
    /// false（取り込んだままの予定）なら、カレンダーごとの設定に従う。
    /// </summary>
    public bool AlarmsEdited { get; init; }

    /// <summary>所属カレンダー（ソース）の ID。</summary>
    public string SourceId { get; init; } = string.Empty;

    public bool IsCancelled =>
        string.Equals(Status, "CANCELLED", StringComparison.OrdinalIgnoreCase);

    /// <summary>継続時間。展開した各回の終了時刻を求めるのに使う。</summary>
    public TimeSpan Duration
    {
        get
        {
            var d = End.Value - Start.Value;
            return d < TimeSpan.Zero ? TimeSpan.Zero : d;
        }
    }

    public CalendarEvent WithSourceId(string sourceId) => Clone(sourceId);

    private CalendarEvent Clone(string sourceId) => new()
    {
        Uid = Uid,
        RecurrenceId = RecurrenceId,
        Summary = Summary,
        Description = Description,
        Location = Location,
        Start = Start,
        End = End,
        Rule = Rule,
        ExDates = ExDates,
        Sequence = Sequence,
        LastModified = LastModified,
        DtStamp = DtStamp,
        Categories = Categories,
        Status = Status,
        Organizer = Organizer,
        Attendees = Attendees,
        Alarms = Alarms,
        AlarmsEdited = AlarmsEdited,
        SourceId = sourceId,
    };

    /// <summary>
    /// 同一 UID の 2 件について、どちらが新しい世代かを判定する（要求 2.6）。
    /// 正なら <paramref name="candidate"/> が新しい。0 は判定できない（後から来た側を採用する）。
    ///
    /// SEQUENCE を比べ、同じなら双方が LAST-MODIFIED を持つときだけ比べる。
    /// DTSTAMP は判定に使わない。出力のたびに付け直す生成元が多く、またマスタの書き出しでは
    /// DTSTAMP の無い予定に書き出し時刻を補うため、比べると購読側の更新が「古い」と誤判定される。
    /// </summary>
    public static int CompareGeneration(CalendarEvent candidate, CalendarEvent existing)
    {
        if (candidate.Sequence != existing.Sequence)
        {
            return candidate.Sequence.CompareTo(existing.Sequence);
        }

        if (candidate.LastModified is { } a && existing.LastModified is { } b)
        {
            return a.Value.CompareTo(b.Value);
        }

        return 0;
    }
}

/// <summary>同一 UID のマスタと例外回のまとまり。</summary>
public sealed class EventGroup
{
    public required CalendarEvent Master { get; init; }

    public IReadOnlyList<CalendarEvent> Overrides { get; init; } = Array.Empty<CalendarEvent>();
}

/// <summary>表示単位の 1 回分。ローカル時刻に変換済み。</summary>
public sealed class EventOccurrence
{
    public required CalendarEvent Event { get; init; }

    public required DateTimeOffset Start { get; init; }

    public required DateTimeOffset End { get; init; }

    public bool IsAllDay => Event.IsAllDay;

    public string Uid => Event.Uid;

    public string SourceId => Event.SourceId;

    public string Summary => Event.Summary;

    public string Location => Event.Location;
}
