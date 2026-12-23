using Calendar.Core.Models;
using Calendar.Core.Services;
using Xunit;

namespace Calendar.Core.Tests;

/// <summary>色の計算と、入力欄のプレースホルダーの色。</summary>
public class PlaceholderColorTests
{
    public static TheoryData<string> PresetsWithColors()
    {
        var data = new TheoryData<string>();
        foreach (var preset in ColorPresets.All.Where(p => p.TextPrimary is not null))
        {
            data.Add(preset.Id);
        }

        return data;
    }

    [Fact]
    public void 混ぜる割合の両端は元の色になる()
    {
        Assert.Equal("#000000", ColorMath.Mix("#000000", "#FFFFFF", 0));
        Assert.Equal("#FFFFFF", ColorMath.Mix("#000000", "#FFFFFF", 1));
        Assert.Equal("#808080", ColorMath.Mix("#000000", "#FFFFFF", 0.5));
    }

    [Fact]
    public void コントラスト比は白と黒で_21()
    {
        Assert.Equal(21, ColorMath.ContrastRatio("#FFFFFF", "#000000"), 3);
        Assert.Equal(1, ColorMath.ContrastRatio("#123456", "#123456"), 3);
    }

    [Fact]
    public void 形式の違う色は読まない()
    {
        Assert.Throws<FormatException>(() => ColorMath.Parse("#12345"));
    }

    [Fact]
    public void Windows_標準は色を決めず_App_xaml_のスタイルに任せる()
    {
        Assert.Null(PlaceholderColors.Resolve(ColorPresets.Default));
    }

    [Theory]
    [InlineData(false, PlaceholderColors.WindowsLight, "#000000", "#F3F3F3", "#FBFBFB")]
    [InlineData(true, PlaceholderColors.WindowsDark, "#FFFFFF", "#202020", "#2B2B2B")]
    public void Windows_標準の色も入力欄の背景に対して読める(
        bool dark, string argb, string text, string background, string card)
    {
        var alpha = Convert.ToInt32(argb.Substring(1, 2), 16) / 255.0;
        foreach (var surface in PlaceholderColors.InputBackgrounds(dark, background, card))
        {
            var contrast = ColorMath.ContrastRatio(ColorMath.Mix(surface, "#" + argb[3..], alpha), surface);

            Assert.True(contrast >= PlaceholderColors.MinContrast, $"{surface}: {contrast:F2}");
            Assert.True(contrast <= ColorMath.ContrastRatio(text, surface) * 0.6, $"{surface}: 本文に近い（{contrast:F2}）");
        }
    }

    [Fact]
    public void Windows_標準の色は_App_xaml_と揃っている()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var xaml = File.ReadAllText(Path.Combine(root, "src", "Calendar.App", "App.xaml"));

        Assert.Contains($"x:Key=\"AppPlaceholderBrush\" Color=\"{PlaceholderColors.WindowsLight}\"", xaml);
        Assert.Contains($"x:Key=\"AppPlaceholderBrush\" Color=\"{PlaceholderColors.WindowsDark}\"", xaml);
    }

    [Theory]
    [MemberData(nameof(PresetsWithColors))]
    public void プレースホルダーは入力欄の背景に対して読め_本文よりはっきり薄い(string id)
    {
        var preset = ColorPresets.Resolve(id);
        var placeholder = PlaceholderColors.Resolve(preset);

        Assert.NotNull(placeholder);
        foreach (var surface in PlaceholderColors.InputBackgrounds(
                     preset.Base == PresetBase.Dark, preset.Layer!, preset.Background!))
        {
            var contrast = ColorMath.ContrastRatio(placeholder!, surface);
            Assert.True(contrast >= PlaceholderColors.MinContrast, $"{id} {surface}: {contrast:F2}");
        }

        // 入力した値は、プリセットの本文の色ではなく WinUI の既定の色で描かれる（画面で実測）。そのコントラストの 6 割以下に抑える。
        var main = PlaceholderColors.InputBackgrounds(preset.Base == PresetBase.Dark, preset.Layer!)[0];
        var primary = ColorMath.ContrastRatio(preset.Base == PresetBase.Dark ? "#FFFFFF" : "#1B1B1B", main);
        var own = ColorMath.ContrastRatio(placeholder!, main);
        Assert.True(own <= primary * 0.6, $"{id}: 入力した値 {primary:F2} に対して {own:F2}");
    }
}
