using Calendar.Core.Models;

namespace Calendar.Core.Services;

/// <summary>
/// 入力欄のプレースホルダー（「件名」「場所」など、未入力のときに出す説明）の文字色。
///
/// WinUI の既定は本文に近い濃さの <c>TextFillColorSecondaryBrush</c> で、入力済みに見える。
/// カラーテーマでは、面の色に本文の色を混ぜて、本文よりはっきり薄く、それでも読める色を作る。
/// </summary>
public static class PlaceholderColors
{
    /// <summary>入力欄の背景とのコントラスト比の下限。通常の大きさの文字の基準（WCAG 2.2 AA。プレースホルダーも対象）。</summary>
    public const double MinContrast = 4.5;

    /// <summary>本文の色を混ぜる割合の初期値。下限に届かなければ本文の色へ寄せていく。</summary>
    public const double StartAmount = 0.45;

    private const double Step = 0.01;

    /// <summary>Windows 標準（色を持たないプリセット）のライト用（#AARRGGBB）。App.xaml の <c>AppPlaceholderBrush</c> と揃える。</summary>
    public const string WindowsLight = "#8F000000";

    /// <summary>Windows 標準のダーク用（#AARRGGBB）。App.xaml の <c>AppPlaceholderBrush</c> と揃える。</summary>
    public const string WindowsDark = "#99FFFFFF";

    /// <summary>
    /// カラーテーマのプリセットのプレースホルダー色（#RRGGBB）を求める。
    /// 面（<see cref="ColorPreset.Layer"/>。無ければ背景）か本文の色を持たないプリセット（Windows 標準）は null で、
    /// そのときは App.xaml の TextBox のスタイルの色を使う。
    /// </summary>
    public static string? Resolve(ColorPreset preset)
    {
        var surface = preset.Layer ?? preset.Background;
        var text = preset.TextPrimary;
        if (surface is null || text is null)
        {
            return null;
        }

        var backgrounds = InputBackgrounds(preset.Base == PresetBase.Dark, surface, preset.Background ?? surface);
        for (var amount = StartAmount; amount < 1; amount += Step)
        {
            var color = ColorMath.Mix(surface, text, amount);
            if (backgrounds.All(b => ColorMath.ContrastRatio(color, b) >= MinContrast))
            {
                return color;
            }
        }

        return text;
    }

    /// <summary>
    /// 入力欄の背景になりうる色。WinUI の入力欄は、半透明の白をダイアログや <paramref name="under"/>（面・背景）の上に重ねて塗る。
    /// 通常・ホバー・フォーカスの塗りの違いを含める。
    /// </summary>
    public static IReadOnlyList<string> InputBackgrounds(bool dark, params string[] under)
    {
        // ダイアログの地の色と、入力欄の塗り（ControlFillColorDefault / Secondary）の白の割合、フォーカス時の色。
        var (dialog, fills, focused) = dark
            ? ("#2B2B2B", new[] { 0x0F / 255.0, 0x15 / 255.0 }, "#1E1E1E")
            : ("#FFFFFF", new[] { 0xB3 / 255.0, 0x80 / 255.0 }, "#FFFFFF");
        return under.Append(dialog)
            .SelectMany(u => fills.Select(f => ColorMath.Mix(u, "#FFFFFF", f)))
            .Append(focused)
            .Distinct()
            .ToArray();
    }
}
