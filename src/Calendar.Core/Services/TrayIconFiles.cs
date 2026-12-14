namespace Calendar.Core.Services;

/// <summary>
/// 通知領域（トレイ）のアイコンのファイル名を、Windows のシステム配色から決める。
///
/// 通知領域のアイコンは透明背景の線画なので、タスクバーの明暗に合わせて線の色を選ぶ。
/// タスクバーの明暗は <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize</c> の
/// <c>SystemUsesLightTheme</c>（アプリの明暗 <c>AppsUseLightTheme</c> とは別に選べる）。
/// レジストリを読むのはアプリ側（<c>TrayIcon</c>）で、ここでは読んだ値から判断だけする（テストのため）。
/// </summary>
public static class TrayIconFiles
{
    /// <summary>ライトのタスクバー用（黒い線画）。</summary>
    public const string ForLightTaskbar = "calendar-tray-black.ico";

    /// <summary>ダークのタスクバー用（白い線画）。</summary>
    public const string ForDarkTaskbar = "calendar-tray-white.ico";

    /// <summary>線画を読み込めないときに使う本体のアイコン（背景付きなので明暗を問わず見える）。</summary>
    public const string Fallback = "calendar.ico";

    /// <summary>
    /// <c>SystemUsesLightTheme</c> の値から、使うアイコンのファイル名を返す。
    /// 値が 0 以外の数値ならライト、0 ならダーク。値が無い・数値でないときはダークとみなす
    /// （ライトのタスクバーを選べない Windows 10 1809 以前には値が無く、タスクバーは常にダーク）。
    /// </summary>
    /// <param name="systemUsesLightTheme">レジストリから読んだ値（DWORD なら <see cref="int"/>）。無ければ null。</param>
    public static string Choose(object? systemUsesLightTheme) =>
        systemUsesLightTheme is int value && value != 0 ? ForLightTaskbar : ForDarkTaskbar;
}
