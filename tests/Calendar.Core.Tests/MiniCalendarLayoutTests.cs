using Calendar.Core.Services;
using Xunit;

namespace Calendar.Core.Tests;

public class MiniCalendarLayoutTests
{
    private const double Row = 22;
    private const double Chrome = 30;

    [Fact]
    public void 一覧の高さは件数に応じて伸びる()
    {
        var two = MiniCalendarLayout.TodayList(2, Row, Chrome, 1000);
        var five = MiniCalendarLayout.TodayList(5, Row, Chrome, 1000);

        Assert.Equal(new TodayListLayout(2, 0, Chrome + (2 * Row)), two);
        Assert.Equal(new TodayListLayout(5, 0, Chrome + (5 * Row)), five);
    }

    [Fact]
    public void 予定が無くても1行ぶんの高さを取る()
    {
        Assert.Equal(new TodayListLayout(0, 0, Chrome + Row), MiniCalendarLayout.TodayList(0, Row, Chrome, 1000));
    }

    [Fact]
    public void 上限を超えると収まる件数と他N件にする()
    {
        // 上限 30 + 22*4 = 118 → 4 行ぶん。3 件 + 「他 7 件」。
        var layout = MiniCalendarLayout.TodayList(10, Row, Chrome, 118);

        Assert.Equal(new TodayListLayout(3, 7, Chrome + (4 * Row)), layout);
        Assert.True(layout.Height <= 118);
    }

    [Fact]
    public void ちょうど収まるなら省略しない()
    {
        Assert.Equal(new TodayListLayout(4, 0, Chrome + (4 * Row)),
            MiniCalendarLayout.TodayList(4, Row, Chrome, Chrome + (4 * Row)));
    }

    [Fact]
    public void 上限が極端に低くても他N件の1行は出す()
    {
        Assert.Equal(new TodayListLayout(0, 5, Chrome + Row), MiniCalendarLayout.TodayList(5, Row, Chrome, 10));
    }
}
