using Calendar.Core.Services;
using Xunit;

namespace Calendar.Core.Tests;

/// <summary>月表示のセルに出す予定バーの本数。実測値を与えて計算だけを検証する。</summary>
public class MonthCellLayoutTests
{
    // 0.4.0 の不具合を再現した条件（1280×720・100% 相当）: 行 97px、余白 7、日付 18、バー 17。
    private const double Row = 97;
    private const double Chrome = 7;
    private const double DayNumber = 18;
    private const double ChipPitch = 17;

    [Fact]
    public void 収まる本数は使える高さをバーの高さで割った値()
    {
        // (97 - 7 - 18) / 17 = 4.2 → 4 本
        Assert.Equal(4, MonthCellLayout.Capacity(Row, Chrome, DayNumber, ChipPitch));
    }

    [Fact]
    public void バーが高くなれば収まる本数は減る()
    {
        // 0.4.0 で選択枠が高さを消費していたときの実測（20px）。固定値 17 のままだと 1 本多く見積もる。
        Assert.Equal(3, MonthCellLayout.Capacity(Row, Chrome, DayNumber, 20));
    }

    [Fact]
    public void 超過時は最後の1本を他N件に置き換える()
    {
        Assert.Equal(3, MonthCellLayout.Shown(7, 4));
        Assert.True(MonthCellLayout.HasOverflow(7, 4));
    }

    [Fact]
    public void 収まるときは全件出して他N件を出さない()
    {
        Assert.Equal(4, MonthCellLayout.Shown(4, 4));
        Assert.False(MonthCellLayout.HasOverflow(4, 4));
    }

    [Fact]
    public void 出す本数と他N件の行はセルに収まる()
    {
        const double moreLine = 16; // 「他 N 件」(10px 文字) + 余白
        for (var row = 60; row <= 300; row++)
        {
            var capacity = MonthCellLayout.Capacity(row, Chrome, DayNumber, ChipPitch);
            var shown = MonthCellLayout.Shown(capacity + 3, capacity);
            var used = (shown * ChipPitch) + moreLine;
            var usable = row - Chrome - DayNumber;

            // 極端に低い行（最低 1 本）は例外として、それ以外ははみ出さないこと。
            if (capacity > MonthCellLayout.MinCapacity)
            {
                Assert.True(used <= usable, $"row={row}: used={used} usable={usable}");
            }
        }
    }

    [Theory]
    [InlineData(2026, 9, 5)]  // 火曜始まり 30 日: 5 週で収まる（6 週目が丸ごと翌月になっていた月）
    [InlineData(2026, 5, 6)]  // 金曜始まり 31 日: 31 日が 6 週目に入る
    [InlineData(2026, 8, 6)]  // 土曜始まり 31 日: 30・31 日が 6 週目に入る
    [InlineData(2026, 2, 5)]  // 日曜始まり 28 日: 4 週で足りるが 5 週に揃える
    [InlineData(2026, 1, 5)]  // 木曜始まり 31 日: ちょうど 5 週
    public void 週数は基本5週で収まらない月だけ6週(int year, int month, int expected)
    {
        Assert.Equal(expected, MonthCellLayout.WeekCount(year, month));
    }

    [Fact]
    public void 土曜始まりの30日月は6週になる()
    {
        // 2029 年 9 月は土曜始まりの 30 日。31 日ない月でも 6 週目が必要になる。
        Assert.Equal(DayOfWeek.Saturday, new DateOnly(2029, 9, 1).DayOfWeek);
        Assert.Equal(6, MonthCellLayout.WeekCount(2029, 9));
    }

    [Fact]
    public void どの月も全日付がグリッドに収まる()
    {
        // 400 年でグレゴリオ暦の曜日と閏年の組み合わせが一巡するため、全パターンを網羅できる。
        for (var year = 2000; year < 2400; year++)
        {
            for (var month = 1; month <= 12; month++)
            {
                var weeks = MonthCellLayout.WeekCount(year, month);
                Assert.InRange(weeks, 5, 6);

                var first = new DateOnly(year, month, 1);
                var gridStart = first.AddDays(-(int)first.DayOfWeek);
                var gridEnd = gridStart.AddDays(weeks * 7);
                var last = new DateOnly(year, month, DateTime.DaysInMonth(year, month));

                Assert.True(last < gridEnd, $"{year}-{month}: 末日 {last} がグリッド外");

                // 6 週にするのは必要なときだけ（5 週で収まるなら 5 週）。
                if (weeks == 6)
                {
                    Assert.True(last >= gridStart.AddDays(35), $"{year}-{month}: 5 週で収まるのに 6 週");
                }
            }
        }
    }

    [Fact]
    public void 本数は上下限で丸める()
    {
        Assert.Equal(MonthCellLayout.MinCapacity, MonthCellLayout.Capacity(10, Chrome, DayNumber, ChipPitch));
        Assert.Equal(MonthCellLayout.MaxCapacity, MonthCellLayout.Capacity(10000, Chrome, DayNumber, ChipPitch));
        Assert.Equal(MonthCellLayout.MinCapacity, MonthCellLayout.Capacity(Row, Chrome, DayNumber, 0));
    }
}
