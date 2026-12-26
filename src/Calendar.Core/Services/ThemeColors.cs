using Calendar.Core.Models;

namespace Calendar.Core.Services;

/// <summary>画面のコードが描く部分で使う、明暗で変わる色の種類。</summary>
public enum ThemeColor
{
    /// <summary>ウィンドウの背景。</summary>
    Background,

    /// <summary>平日の曜日・日付など、本文の文字。</summary>
    Text,

    /// <summary>月のセルの枠線。</summary>
    Stroke,

    /// <summary>今日の印や選択枠。</summary>
    Accent,

    /// <summary>入力の誤りを伝える文字。</summary>
    Critical,
}

/// <summary>
/// コードから要素を作る部分（月のセルなど）の色を、画面の明暗から決める。
///
/// XAML の <c>{ThemeResource}</c> と違い、コードで <c>Application.Current.Resources</c> から取った色は、
/// アプリのテーマ設定ではなく Windows の明暗の色になる。明暗ごとの値をここに持ち、画面の明暗で選ぶ。
/// </summary>
public static class ThemeColors
{
    /// <summary>
    /// 色（#RRGGBB か #AARRGGBB）を求める。プリセットが色を持てばそれを、無ければ WinUI の既定と同じ値を返す。
    /// null はシステムのアクセントを使う指定で、色は <see cref="AccentResourceKey"/> のリソースから取る。
    /// </summary>
    public static string? Resolve(ThemeColor color, ColorPreset preset, bool dark) => color switch
    {
        ThemeColor.Background => preset.Background ?? (dark ? "#202020" : "#F3F3F3"),
        ThemeColor.Text => preset.TextPrimary ?? (dark ? "#FFFFFF" : "#E4000000"),
        ThemeColor.Stroke => preset.Stroke ?? (dark ? "#19000000" : "#0F000000"),
        ThemeColor.Critical => dark ? "#FF99A4" : "#C42B1C",
        ThemeColor.Accent => preset.Accent,
        _ => throw new ArgumentOutOfRangeException(nameof(color)),
    };

    /// <summary>システムのアクセントのうち、その明暗で使う濃さ。この色自体は Windows の明暗で変わらない。</summary>
    public static string AccentResourceKey(bool dark) => dark ? "SystemAccentColorLight2" : "SystemAccentColorDark1";

    /// <summary>同じ役割の WinUI のブラシ。ハイコントラストでは、明暗によらず専用の色になるこちらを使う。</summary>
    public static string BrushKey(ThemeColor color) => color switch
    {
        ThemeColor.Background => "ApplicationPageBackgroundThemeBrush",
        ThemeColor.Text => "TextFillColorPrimaryBrush",
        ThemeColor.Stroke => "CardStrokeColorDefaultBrush",
        ThemeColor.Critical => "SystemFillColorCriticalBrush",
        ThemeColor.Accent => "AccentFillColorDefaultBrush",
        _ => throw new ArgumentOutOfRangeException(nameof(color)),
    };
}