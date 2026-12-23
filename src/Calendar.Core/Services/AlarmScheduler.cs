using Calendar.Core.Models;

namespace Calendar.Core.Services;

/// <summary>
/// 鳴らす時刻が来た通知を取り出す。App 側のタイマーが <see cref="Check"/> を呼び、返った通知を表示する。
///
/// 前に確かめた時刻から今までに鳴るはずだった通知を返すので、スリープ中やアプリの停止中に過ぎた分も拾える。
/// 遅れた通知は、予定がまだ終わっていないものだけを返す。
/// 予定の開始が変わって、鳴らす時刻を過ぎてしまった通知は、予定が始まる前ならすぐに返す。
/// </summary>
public sealed class AlarmScheduler
{
    /// <summary>これより遅れなければ「時刻どおり」とみなし、予定の終了に関わらず鳴らす（長さ 0 の予定のため）。</summary>
    public static readonly TimeSpan Grace = TimeSpan.FromMinutes(2);

    /// <summary>止まっていた間の通知をさかのぼる上限。</summary>
    public static readonly TimeSpan MaxCatchUp = TimeSpan.FromDays(30);

    /// <summary>
    /// 鳴らす通知が無くても、確かめた時刻をこの間隔で記録する。電源断などで <see cref="Stop"/> を通らずに終わったとき、
    /// 次の起動で古い時刻からさかのぼりすぎないため。
    /// </summary>
    private static readonly TimeSpan RecordInterval = TimeSpan.FromHours(1);

    /// <summary>先の通知をまとめて求めておく長さ。</summary>
    private static readonly TimeSpan Horizon = TimeSpan.FromDays(1);

    private readonly CalendarService _service;
    private readonly Func<DateTimeOffset> _now;
    private DateTimeOffset _checked;
    private DateTimeOffset _plannedUntil;
    private IReadOnlyList<AlarmNotice> _plan = Array.Empty<AlarmNotice>();
    private bool _stale = true;

    /// <summary>予定や設定の変更は別スレッドからも届くので、確認と基準の取り直しが重ならないようにする。</summary>
    private readonly object _gate = new();

    private bool _enabled;

    /// <summary>前に計画を求めたときの予定。開始が変わった予定を見つけるために比べる。</summary>
    private IReadOnlyDictionary<string, SourceSnapshot> _known;

    public AlarmScheduler(CalendarService service, Func<DateTimeOffset>? now = null)
    {
        _service = service;
        _now = now ?? (() => DateTimeOffset.Now);
        var current = _now();
        _checked = service.LastAlarmCheck is { } last && last < current
            ? (last > current - MaxCatchUp ? last : current - MaxCatchUp)
            : current;

        if (service.LastAlarmCheck is null)
        {
            service.LastAlarmCheck = _checked;
        }

        _known = Snapshots();
        _enabled = service.NotificationsEnabled;
        service.Changed += (_, _) => OnChanged();
    }

    private void OnChanged()
    {
        lock (_gate)
        {
            // 次の確認で求め直す。
            _stale = true;

            // 通知のオン／オフを切り替えたら、その時点を基準にし直す。確認を待つと、オフにしてすぐ戻したときに
            // オフの間の変更や過ぎた通知を拾ってしまう。
            if (_enabled != _service.NotificationsEnabled)
            {
                _enabled = !_enabled;
                Rebase(_now());
            }
        }
    }

    /// <summary>ここまでの予定と通知を確かめ終えたことにする。</summary>
    private void Rebase(DateTimeOffset now)
    {
        _checked = now;
        _known = Snapshots();
        _plan = Array.Empty<AlarmNotice>();
        _stale = true;
    }

    /// <summary>次に鳴る時刻。先の <see cref="Horizon"/> に無ければ null。</summary>
    public DateTimeOffset? Next => _plan.Count > 0 ? _plan[0].FireAt : null;

    /// <summary>鳴らす時刻が来た通知を返し、ここまで確かめたことにする。</summary>
    public IReadOnlyList<AlarmNotice> Check()
    {
        lock (_gate)
        {
            return CheckCore();
        }
    }

    private IReadOnlyList<AlarmNotice> CheckCore()
    {
        var now = _now();
        if (now < _checked)
        {
            // 時計が戻された。今から数え直す。もう出した分は、計画を求めるときに除く。
            _checked = now;
            _stale = true;
        }

        if (!_service.NotificationsEnabled)
        {
            // オフの間に過ぎた分は、オンに戻しても鳴らさない。
            Rebase(now);
            return _plan;
        }

        IReadOnlyList<AlarmNotice> moved = Array.Empty<AlarmNotice>();
        if (_stale || now >= _plannedUntil)
        {
            _stale = false;
            _plannedUntil = now + Horizon;
            var snapshots = Snapshots();
            var sources = _service.Sources.Where(s => s.IsVisible).ToArray();
            _plan = AlarmPlanner.Between(
                _service.Store, sources, _service.AlarmDefaults, _checked, _plannedUntil)
                .Where(n => !_service.IsAlarmDelivered(n))
                .ToArray();

            // 前に確かめた時刻より前の通知は、上の計画に入らない。開始が変わった回は、その分も合わせて 1 件にまとめる。
            moved = AlarmPlanner.PassedByMove(
                _service.Store, sources, _service.AlarmDefaults, _known, now - MaxCatchUp, _checked, now);
            _known = snapshots;
        }

        _checked = now;
        var passed = _plan.TakeWhile(n => n.FireAt <= now).ToArray();
        if (passed.Length == 0 && moved.Count == 0)
        {
            if (_service.LastAlarmCheck is not { } last || last > now || now - last >= RecordInterval)
            {
                _service.LastAlarmCheck = now;
            }

            return Array.Empty<AlarmNotice>();
        }

        _plan = _plan.Skip(passed.Length).ToArray();

        // 鳴らした分を、次の起動でも時計が戻されたときでも繰り返さないよう、鳴らすたびに記録する。
        // 開始が変わった回は、まとめた 1 件だけにする。まだ始まっていなければ、どれだけ過ぎていても出す。
        var movedTags = moved.Select(AlarmToast.Tag).ToHashSet();
        var due = passed.Where(n => !movedTags.Contains(AlarmToast.Tag(n)))
            .Concat(moved.Where(n => !_service.IsAlarmDelivered(n)))
            .Where(n => now - n.FireAt <= Grace || n.Occurrence.End > now || n.Occurrence.Start > now)
            .OrderBy(n => n.FireAt)
            .ToArray();
        _service.RecordDeliveredAlarms(due, now, now - MaxCatchUp);
        return due;
    }

    private Dictionary<string, SourceSnapshot> Snapshots() => new(_service.Store.Snapshots, StringComparer.Ordinal);

    /// <summary>終了するとき、確かめた時刻を記録する。次の起動はここから先の分を拾う。</summary>
    public void Stop() => _service.LastAlarmCheck = _checked;
}
