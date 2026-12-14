using Calendar.Core.Services;
using Xunit;

namespace Calendar.Core.Tests;

public class MiniCalendarPlacementTests
{
    // 3840x2160 のモニターで、下端に高さ 96 のタスクバーがある想定（200%）。
    private static readonly PixelRect Work = new(0, 0, 3840, 2064);

    private const int Width = 800;
    private const int Height = 1000;
    private const int Margin = 24;

    [Fact]
    public void 既定は作業領域の右下に寄せる()
    {
        var r = MiniCalendarPlacement.Compute(Work, Width, Height, Margin);

        Assert.Equal(new PixelRect(3840 - 800 - 24, 2064 - 1000 - 24, 800, 1000), r);
    }

    [Fact]
    public void 隠れたインジケーターの一覧と重なるときは一覧の上へ置く()
    {
        // タスクバーの「^」の上に開く一覧（右下寄り）。
        var overflow = new PixelRect(3200, 1700, 400, 340);

        var r = MiniCalendarPlacement.Compute(Work, Width, Height, Margin, overflow);

        Assert.Equal(3840 - 800 - 24, r.X);
        Assert.Equal(1700 - 1000 - 24, r.Y);
        Assert.False(r.IntersectsWith(overflow));
    }

    [Fact]
    public void 一覧の上に収まらなければ一覧の左へ置く()
    {
        // 作業領域が低く、一覧の上にミニカレンダーが入らない。
        var work = new PixelRect(0, 0, 3840, 1400);
        var overflow = new PixelRect(3200, 900, 400, 476);

        var r = MiniCalendarPlacement.Compute(work, Width, Height, Margin, overflow);

        Assert.Equal(3200 - 800 - 24, r.X);
        Assert.Equal(1400 - 1000 - 24, r.Y);
        Assert.False(r.IntersectsWith(overflow));
    }

    [Fact]
    public void 一覧と重ならなければ右下のままにする()
    {
        var overflow = new PixelRect(100, 1700, 400, 340);

        var r = MiniCalendarPlacement.Compute(Work, Width, Height, Margin, overflow);

        Assert.Equal(MiniCalendarPlacement.Compute(Work, Width, Height, Margin), r);
    }

    [Fact]
    public void 作業領域の原点がずれたモニターでも右下に寄せる()
    {
        // 左側に置いたサブモニター（負の座標）。
        var work = new PixelRect(-1920, 0, 1920, 1040);

        var r = MiniCalendarPlacement.Compute(work, 400, 500, 12);

        Assert.Equal(new PixelRect(-400 - 12, 1040 - 500 - 12, 400, 500), r);
    }

    [Fact]
    public void 作業領域より大きいときははみ出さないよう左上に合わせる()
    {
        var work = new PixelRect(0, 0, 600, 700);

        var r = MiniCalendarPlacement.Compute(work, Width, Height, Margin);

        Assert.Equal(0, r.X);
        Assert.Equal(0, r.Y);
    }
}
