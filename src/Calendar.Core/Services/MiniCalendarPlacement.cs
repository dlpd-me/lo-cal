namespace Calendar.Core.Services;

/// <summary>画面上の矩形（物理ピクセル）。</summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;

    public int Bottom => Y + Height;

    public bool Contains(int x, int y) => x >= X && x < Right && y >= Y && y < Bottom;

    public bool IntersectsWith(PixelRect other) =>
        X < other.Right && other.X < Right && Y < other.Bottom && other.Y < Bottom;
}

/// <summary>
/// ミニカレンダーの表示位置。
///
/// 通知領域のフライアウトと同じく、作業領域（タスクバーを除いた範囲）の右下に寄せる。
/// アイコンが隠れたインジケーター（タスクバーの「^」で開く一覧）にある場合は、その一覧に
/// ミニカレンダーが隠れないよう、一覧の上へずらす。上に収まらなければ一覧の左に置く。
/// </summary>
public static class MiniCalendarPlacement
{
    /// <param name="workArea">表示するモニターの作業領域。</param>
    /// <param name="width">ミニカレンダーの幅（物理ピクセル）。</param>
    /// <param name="height">ミニカレンダーの高さ（物理ピクセル）。</param>
    /// <param name="margin">作業領域の端や避ける範囲との間隔（物理ピクセル）。</param>
    /// <param name="avoid">重ねたくない範囲（隠れたインジケーターの一覧）。無ければ null。</param>
    public static PixelRect Compute(PixelRect workArea, int width, int height, int margin, PixelRect? avoid = null)
    {
        var x = workArea.Right - width - margin;
        var y = workArea.Bottom - height - margin;

        if (avoid is { } a && new PixelRect(x, y, width, height).IntersectsWith(a))
        {
            var above = a.Y - height - margin;
            if (above >= workArea.Y + margin)
            {
                // 右下に寄せたまま、一覧の上へ上げる。
                y = above;
            }
            else
            {
                // 上に収まらなければ、下端は揃えたまま一覧の左へ置く。
                x = a.X - width - margin;
            }
        }

        // どの場合も作業領域からはみ出さないようにする（ウィンドウが作業領域より大きいときは左上を優先）。
        x = Math.Max(workArea.X, Math.Min(x, workArea.Right - width));
        y = Math.Max(workArea.Y, Math.Min(y, workArea.Bottom - height));
        return new PixelRect(x, y, width, height);
    }
}
