using Calendar.Core.Models;
using Calendar.Core.Services;
using Xunit;

namespace Calendar.Core.Tests;

/// <summary>週・日表示で予定を横に並べる配置計算（重なりのレーンと列幅）。</summary>
public class TimeGridLayoutTests
{
    private static EventOccurrence At(string summary, int startHour, int endHour)
    {
        var start = new DateTime(2026, 9, 10, startHour, 0, 0);
        var end = new DateTime(2026, 9, 10, endHour, 0, 0);
        return new EventOccurrence
        {
            Event = new CalendarEvent
            {
                Uid = summary,
                Summary = summary,
                Start = CalDateTime.FromFloating(start),
                End = CalDateTime.FromFloating(end),
            },
            Start = new DateTimeOffset(start, TimeSpan.FromHours(9)),
            End = new DateTimeOffset(end, TimeSpan.FromHours(9)),
        };
    }

    private static LanePlacement Find(IEnumerable<LanePlacement> placements, string summary) =>
        placements.Single(p => p.Occurrence.Summary == summary);

    [Fact]
    public void 重ならない予定は同じレーンに並ぶ()
    {
        var lanes = TimeGridLayout.AssignLanes(new[] { At("朝", 9, 10), At("昼", 13, 14) });

        Assert.All(lanes, p => Assert.Equal(0, p.Lane));
        Assert.All(lanes, p => Assert.Equal(1, p.LaneCount));
    }

    [Fact]
    public void 重なる予定は別レーンに分かれる()
    {
        var lanes = TimeGridLayout.AssignLanes(new[] { At("A", 9, 11), At("B", 10, 12) });

        Assert.Equal(0, Find(lanes, "A").Lane);
        Assert.Equal(1, Find(lanes, "B").Lane);
        Assert.All(lanes, p => Assert.Equal(2, p.LaneCount));
    }

    [Fact]
    public void 重なりの塊ごとに列数が決まる()
    {
        // 午前は 2 件が重なり、午後は 1 件だけ。塊をまたいで列数を共有しない。
        var lanes = TimeGridLayout.AssignLanes(new[]
        {
            At("A", 9, 11), At("B", 10, 12), At("C", 15, 16),
        });

        Assert.Equal(2, Find(lanes, "A").LaneCount);
        Assert.Equal(2, Find(lanes, "B").LaneCount);
        Assert.Equal(1, Find(lanes, "C").LaneCount);
    }

    [Fact]
    public void 重なっていない予定は全幅で表示される()
    {
        // 同じ日に 2 件重なる塊があっても、単独の予定は幅が縮まないこと（改善要望）。
        var lanes = TimeGridLayout.AssignLanes(new[]
        {
            At("A", 9, 11), At("B", 10, 12), At("C", 15, 16),
        });
        var total = TimeGridLayout.ColumnTotal(lanes);

        Assert.Equal(total, TimeGridLayout.ColumnSpan(total, Find(lanes, "C").LaneCount));
        Assert.Equal(total / 2, TimeGridLayout.ColumnSpan(total, Find(lanes, "A").LaneCount));
    }

    [Fact]
    public void 列数は塊ごとの列数の最小公倍数になる()
    {
        // 2 件が重なる塊と 3 件が重なる塊が同居する日。どちらも割り切れる 6 列にする。
        var lanes = TimeGridLayout.AssignLanes(new[]
        {
            At("A", 9, 11), At("B", 10, 12),
            At("C", 14, 17), At("D", 15, 18), At("E", 16, 19),
        });

        Assert.Equal(6, TimeGridLayout.ColumnTotal(lanes));
        Assert.Equal(3, TimeGridLayout.ColumnSpan(6, Find(lanes, "A").LaneCount));
        Assert.Equal(2, TimeGridLayout.ColumnSpan(6, Find(lanes, "C").LaneCount));
    }

    [Fact]
    public void 予定が無い日でも列数は1になる()
    {
        var lanes = TimeGridLayout.AssignLanes(Array.Empty<EventOccurrence>());

        Assert.Empty(lanes);
        Assert.Equal(1, TimeGridLayout.ColumnTotal(lanes));
    }
}
