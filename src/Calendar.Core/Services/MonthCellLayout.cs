namespace Calendar.Core.Services;

/// <summary>
/// 月表示の 1 セルに何本の予定バーを出すかの計算。
/// 各要素の高さはフォントで変わるため UI 側で実測し、ここでは寸法から本数だけを決める。
/// </summary>
public static class MonthCellLayout
{
    public const int MinCapacity = 1;

    public const int MaxCapacity = 12;

    /// <summary>月グリッドの基本の週数。</summary>
    public const int PreferredWeeks = 5;

    /// <summary>
    /// 日曜始まりの月グリッドの週数。基本は 5 週とし、月の日付が 5 週に収まらないときだけ 6 週にする。
    /// 5 週に固定すると、1 日が土曜で 30 日以上、または金曜で 31 日ある月（例: 2026 年 5 月・8 月）の
    /// 末日が表示されない。
    /// 4 週で足りる月（例: 2026 年 2 月）も、行の高さを揃えるため 5 週で表示する。
    /// </summary>
    public static int WeekCount(int year, int month)
    {
        var first = new DateOnly(year, month, 1);
        var leading = (int)first.DayOfWeek;
        var days = DateTime.DaysInMonth(year, month);
        var needed = (leading + days + 6) / 7;
        return Math.Max(PreferredWeeks, needed);
    }

    /// <summary>
    /// セルに収まるバーの本数。
    /// </summary>
    /// <param name="rowHeight">セル 1 行の高さ。</param>
    /// <param name="chrome">セルの余白と枠線（バーが置けない部分）。</param>
    /// <param name="dayNumberHeight">日付の高さ（下の余白込み）。</param>
    /// <param name="chipPitch">バー 1 本の高さ（下の余白込み）。</param>
    public static int Capacity(double rowHeight, double chrome, double dayNumberHeight, double chipPitch)
    {
        if (chipPitch <= 0)
        {
            return MinCapacity;
        }

        var usable = rowHeight - chrome - dayNumberHeight;
        return Math.Clamp((int)Math.Floor(usable / chipPitch), MinCapacity, MaxCapacity);
    }

    /// <summary>
    /// 実際に出すバーの本数。収まりきらないときは最後の 1 本を「他 N 件」に置き換える。
    /// 「他 N 件」はバーより低いため、同じ本数で必ず収まる。
    /// </summary>
    public static int Shown(int count, int capacity) =>
        count <= capacity ? count : Math.Max(1, capacity - 1);

    /// <summary>「他 N 件」を出すか。</summary>
    public static bool HasOverflow(int count, int capacity) => count > capacity;
}
