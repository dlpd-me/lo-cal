using System.Collections.Concurrent;
using Calendar.Core.Ics;
using Calendar.Core.Models;

namespace Calendar.Core.Services;

/// <summary>1 ソース分の不変スナップショット。差し替えることで読み取り側をロックしない。</summary>
public sealed class SourceSnapshot
{
    public required string SourceId { get; init; }

    public required IReadOnlyDictionary<string, EventGroup> Groups { get; init; }

    /// <summary>読み込んだ内容のハッシュ。無変更判定に使う（要求 7）。</summary>
    public ulong ContentHash { get; init; }

    public DateTimeOffset LoadedAt { get; init; } = DateTimeOffset.Now;

    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();

    public static SourceSnapshot Empty(string sourceId) => new()
    {
        SourceId = sourceId,
        Groups = new Dictionary<string, EventGroup>(),
    };

    /// <summary>
    /// VEVENT 群を UID でまとめる。同一 UID が複数ある場合は SEQUENCE / LAST-MODIFIED で
    /// 新しい世代を採用する（要求 2.3 / 2.6）。
    /// </summary>
    public static SourceSnapshot Build(
        string sourceId,
        IEnumerable<CalendarEvent> events,
        ulong contentHash = 0,
        IReadOnlyList<string>? warnings = null)
    {
        var masters = new Dictionary<string, CalendarEvent>(StringComparer.Ordinal);
        var overrides = new Dictionary<string, Dictionary<DateTime, CalendarEvent>>(StringComparer.Ordinal);

        foreach (var e in events)
        {
            var normalized = string.IsNullOrEmpty(e.SourceId) || e.SourceId != sourceId
                ? e.WithSourceId(sourceId)
                : e;

            if (normalized.RecurrenceId is { } rid)
            {
                if (!overrides.TryGetValue(normalized.Uid, out var byRid))
                {
                    byRid = new Dictionary<DateTime, CalendarEvent>();
                    overrides[normalized.Uid] = byRid;
                }

                if (!byRid.TryGetValue(rid.Value, out var existingOverride) ||
                    CalendarEvent.CompareGeneration(normalized, existingOverride) >= 0)
                {
                    byRid[rid.Value] = normalized;
                }

                continue;
            }

            if (!masters.TryGetValue(normalized.Uid, out var existing) ||
                CalendarEvent.CompareGeneration(normalized, existing) >= 0)
            {
                masters[normalized.Uid] = normalized;
            }
        }

        var groups = new Dictionary<string, EventGroup>(StringComparer.Ordinal);
        foreach (var (uid, master) in masters)
        {
            var list = overrides.TryGetValue(uid, out var o)
                ? o.Values.OrderBy(x => x.RecurrenceId!.Value.Value).ToArray()
                : Array.Empty<CalendarEvent>();
            groups[uid] = new EventGroup { Master = master, Overrides = list };
        }

        // マスタ不在で例外回だけが存在する場合は、最も早い回をマスタに昇格させる。
        foreach (var (uid, byRid) in overrides)
        {
            if (groups.ContainsKey(uid))
            {
                continue;
            }

            var ordered = byRid.Values.OrderBy(x => x.RecurrenceId!.Value.Value).ToArray();
            groups[uid] = new EventGroup { Master = ordered[0], Overrides = ordered.Skip(1).ToArray() };
        }

        return new SourceSnapshot
        {
            SourceId = sourceId,
            Groups = groups,
            ContentHash = contentHash,
            Warnings = warnings ?? Array.Empty<string>(),
        };
    }

    /// <summary>
    /// 差分検出用のグループ署名。表示や色分けに関わる項目はすべて含める
    /// （漏れがあると、その項目だけの変更で再描画が起きない）。
    /// </summary>
    public static ulong Signature(EventGroup group)
    {
        var text = string.Join('|',
            EventSignatureText(group.Master),
            group.Overrides.Count.ToString(),
            string.Join('\u001e', group.Overrides.Select(EventSignatureText)));
        return Fnv1a.Compute(text);
    }

    private static string EventSignatureText(CalendarEvent e) => string.Join('\u001f',
        e.Uid, e.RecurrenceId?.ToIcsValue() ?? string.Empty,
        e.Start.ToIcsValue(), e.Start.TzId ?? string.Empty, e.End.ToIcsValue(), e.End.TzId ?? string.Empty,
        e.Summary, e.Location, e.Description,
        e.Sequence.ToString(), e.Rule?.Raw ?? string.Empty, e.Status ?? string.Empty,
        string.Join(',', e.ExDates.Select(x => x.ToIcsValue())),
        string.Join(',', e.Categories), e.Organizer ?? string.Empty, string.Join(',', e.Attendees),
        string.Join(',', e.Alarms), e.AlarmsEdited.ToString());
}

/// <summary>1 回の同期で発生した UID 単位の差分（要求 2.3 / 2.4）。</summary>
public sealed class ChangeSet
{
    public required string SourceId { get; init; }

    public IReadOnlyList<string> Added { get; init; } = Array.Empty<string>();

    public IReadOnlyList<string> Updated { get; init; } = Array.Empty<string>();

    public IReadOnlyList<string> Removed { get; init; } = Array.Empty<string>();

    public bool IsEmpty => Added.Count == 0 && Updated.Count == 0 && Removed.Count == 0;

    public static ChangeSet Diff(string sourceId, SourceSnapshot? previous, SourceSnapshot current)
    {
        var added = new List<string>();
        var updated = new List<string>();
        var removed = new List<string>();

        foreach (var (uid, group) in current.Groups)
        {
            if (previous is null || !previous.Groups.TryGetValue(uid, out var old))
            {
                added.Add(uid);
            }
            else if (SourceSnapshot.Signature(old) != SourceSnapshot.Signature(group))
            {
                updated.Add(uid);
            }
        }

        if (previous is not null)
        {
            foreach (var uid in previous.Groups.Keys)
            {
                if (!current.Groups.ContainsKey(uid))
                {
                    removed.Add(uid);
                }
            }
        }

        return new ChangeSet { SourceId = sourceId, Added = added, Updated = updated, Removed = removed };
    }

    public override string ToString() =>
        $"{SourceId}: +{Added.Count} ~{Updated.Count} -{Removed.Count}";
}

/// <summary>全ソースのスナップショットを保持し、期間指定でオカレンスを返す。</summary>
public sealed class CalendarStore
{
    private readonly ConcurrentDictionary<string, SourceSnapshot> _snapshots = new(StringComparer.Ordinal);
    private readonly TimeZoneResolver _timeZones;

    public CalendarStore(TimeZoneResolver? timeZones = null)
    {
        _timeZones = timeZones ?? new TimeZoneResolver();
    }

    public TimeZoneResolver TimeZones => _timeZones;

    /// <summary>スナップショットが差し替わったときに発火する。</summary>
    public event EventHandler<ChangeSet>? Changed;

    public IReadOnlyDictionary<string, SourceSnapshot> Snapshots => _snapshots;

    public SourceSnapshot? GetSnapshot(string sourceId) =>
        _snapshots.TryGetValue(sourceId, out var s) ? s : null;

    public int EventCount => _snapshots.Values.Sum(s => s.Groups.Count);

    /// <summary>スナップショットを差し替え、差分を通知する。差分が無ければ通知しない（要求 7）。</summary>
    public ChangeSet Update(SourceSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        _snapshots.TryGetValue(snapshot.SourceId, out var previous);
        var changes = ChangeSet.Diff(snapshot.SourceId, previous, snapshot);
        _snapshots[snapshot.SourceId] = snapshot;

        if (!changes.IsEmpty)
        {
            Changed?.Invoke(this, changes);
        }

        return changes;
    }

    public void Remove(string sourceId)
    {
        if (_snapshots.TryRemove(sourceId, out var previous))
        {
            var changes = new ChangeSet
            {
                SourceId = sourceId,
                Removed = previous.Groups.Keys.ToArray(),
            };
            if (!changes.IsEmpty)
            {
                Changed?.Invoke(this, changes);
            }
        }
    }

    public void Clear() => _snapshots.Clear();

    /// <summary>指定期間のオカレンスを開始時刻順に返す。</summary>
    public IReadOnlyList<EventOccurrence> GetOccurrences(
        DateTimeOffset from,
        DateTimeOffset to,
        Func<string, bool>? sourceFilter = null)
    {
        var result = new List<EventOccurrence>();
        foreach (var snapshot in _snapshots.Values)
        {
            if (sourceFilter is not null && !sourceFilter(snapshot.SourceId))
            {
                continue;
            }

            foreach (var group in snapshot.Groups.Values)
            {
                result.AddRange(RecurrenceExpander.Expand(group, from, to, _timeZones));
            }
        }

        result.Sort(static (a, b) =>
        {
            var c = a.Start.CompareTo(b.Start);
            if (c != 0)
            {
                return c;
            }

            c = string.CompareOrdinal(a.Summary, b.Summary);
            return c != 0 ? c : string.CompareOrdinal(a.Uid, b.Uid);
        });
        return result;
    }
}
