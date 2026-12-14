using Calendar.Core.Models;

namespace Calendar.Core.Services;

/// <summary>週・日表示で 1 件の予定を置く列位置。</summary>
/// <param name="Occurrence">対象の予定。</param>
/// <param name="Lane">重なりの塊の中での列番号（0 起点）。</param>
/// <param name="LaneCount">その塊の列数。重なりが無い予定は 1 になる。</param>
public readonly record struct LanePlacement(EventOccurrence Occurrence, int Lane, int LaneCount);

/// <summary>
/// 週・日表示のタイムグリッドで、時間が重なる予定を横に並べるための配置計算。
/// UI から切り離してテストできるようにしている。
/// </summary>
public static class TimeGridLayout
{
    /// <summary>列数の上限。塊ごとの列数が極端に増えても幅計算が破綻しないようにする。</summary>
    private const int MaxColumnTotal = 120;

    /// <summary>時間が重なる予定を塊に分け、塊ごとにレーン番号を割り当てる。</summary>
    public static List<LanePlacement> AssignLanes(IEnumerable<EventOccurrence> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        var result = new List<LanePlacement>();
        var group = new List<(EventOccurrence Occurrence, int Lane)>();
        var groupEnd = DateTimeOffset.MinValue;

        void Flush()
        {
            if (group.Count == 0)
            {
                return;
            }

            var count = group.Max(g => g.Lane) + 1;
            foreach (var (occurrence, lane) in group)
            {
                result.Add(new LanePlacement(occurrence, lane, count));
            }

            group.Clear();
        }

        foreach (var occurrence in items.OrderBy(o => o.Start).ThenBy(o => o.End))
        {
            if (group.Count > 0 && occurrence.Start >= groupEnd)
            {
                Flush();
                groupEnd = DateTimeOffset.MinValue;
            }

            var used = group.Where(g => g.Occurrence.End > occurrence.Start)
                .Select(g => g.Lane)
                .ToHashSet();

            var lane = 0;
            while (used.Contains(lane))
            {
                lane++;
            }

            group.Add((occurrence, lane));
            if (occurrence.End > groupEnd)
            {
                groupEnd = occurrence.End;
            }
        }

        Flush();
        return result;
    }

    /// <summary>
    /// タイムグリッドに必要な列数。塊ごとに列数が異なるため、
    /// すべての塊の列数の最小公倍数を取り、どの塊も割り切れる粒度にする。
    /// 列数を塊の最大値に揃えてしまうと、重なっていない予定まで幅が縮んでしまう。
    /// </summary>
    public static int ColumnTotal(IReadOnlyList<LanePlacement> placements)
    {
        ArgumentNullException.ThrowIfNull(placements);

        var total = 1;
        var max = 1;
        foreach (var placement in placements)
        {
            var count = Math.Max(1, placement.LaneCount);
            max = Math.Max(max, count);
            total = Lcm(total, count);
            if (total > MaxColumnTotal)
            {
                // 最小公倍数が大きくなりすぎる場合だけ、従来どおり最大列数に揃える。
                return max;
            }
        }

        return total;
    }

    /// <summary>1 件が占める列幅（<see cref="ColumnTotal"/> を単位とした列数）。</summary>
    public static int ColumnSpan(int columnTotal, int laneCount)
    {
        var count = Math.Max(1, laneCount);
        return Math.Max(1, columnTotal / count);
    }

    private static int Lcm(int a, int b) => a / Gcd(a, b) * b;

    private static int Gcd(int a, int b)
    {
        while (b != 0)
        {
            (a, b) = (b, a % b);
        }

        return a;
    }
}
