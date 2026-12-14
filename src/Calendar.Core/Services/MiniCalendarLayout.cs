namespace Calendar.Core.Services;

/// <summary>ミニカレンダー下部の「今日の予定」一覧の大きさ。</summary>
/// <param name="Shown">一覧に出す予定の件数。</param>
/// <param name="Overflow">出しきれなかった件数（「他 N 件」）。0 なら省略なし。</param>
/// <param name="Height">一覧全体の高さ（論理ピクセル）。</param>
public readonly record struct TodayListLayout(int Shown, int Overflow, double Height);

/// <summary>
/// ミニカレンダーの寸法の計算（UI から切り出してテストする）。
///
/// ミニカレンダーは月表示の部分を固定の大きさとし、その下に今日の予定の一覧を付ける。
/// 一覧の高さは予定の件数で伸び縮みし、ウィンドウが画面（作業領域）に収まる高さを上限とする。
/// 上限を超える分は「他 N 件」の 1 行にまとめる。
/// </summary>
public static class MiniCalendarLayout
{
    /// <summary>
    /// 今日の予定の一覧の大きさ。
    /// 予定が無いときも「予定はありません」の 1 行ぶんの高さを取る。
    /// </summary>
    /// <param name="count">今日の予定の件数。</param>
    /// <param name="rowHeight">1 行の高さ。</param>
    /// <param name="chrome">見出しや余白など、行以外に要る高さ。</param>
    /// <param name="maxHeight">一覧に使える高さの上限（画面に収まる高さ − 月表示の高さ）。</param>
    public static TodayListLayout TodayList(int count, double rowHeight, double chrome, double maxHeight)
    {
        if (rowHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(rowHeight));
        }

        var rows = Math.Max(1, count);
        var needed = chrome + (rows * rowHeight);
        if (needed <= maxHeight)
        {
            return new TodayListLayout(count, 0, needed);
        }

        // 収まる行数。最後の 1 行は「他 N 件」に使う。画面が極端に低くても最低 1 行（「他 N 件」）は出す。
        var fit = Math.Max(1, (int)Math.Floor((maxHeight - chrome) / rowHeight));
        var shown = Math.Clamp(fit - 1, 0, count);
        return new TodayListLayout(shown, count - shown, chrome + ((shown + 1) * rowHeight));
    }
}
