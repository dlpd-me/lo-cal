using System.Text.RegularExpressions;
using Calendar.Core.Models;
using Calendar.Core.Services;
using Xunit;

namespace Calendar.Core.Tests;

/// <summary>コードから描く部分の色を、画面の明暗で選ぶ。</summary>
public class ThemeColorTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Windows_標準の本文とエラーの文字は_同じ明暗の背景の上で読める(bool dark)
    {
        var background = ThemeColors.Resolve(ThemeColor.Background, ColorPresets.Default, dark)!;

        foreach (var color in new[] { ThemeColor.Text, ThemeColor.Critical })
        {
            var hex = Opaque(ThemeColors.Resolve(color, ColorPresets.Default, dark)!, background);
            var contrast = ColorMath.ContrastRatio(hex, background);
            Assert.True(contrast >= 4.5, $"{color}: {contrast:F2}");
        }
    }

    [Fact]
    public void 色を持つプリセットでは_明暗の指定によらずプリセットの色になる()
    {
        var preset = ColorPresets.Resolve("lo-cal-light");

        foreach (var dark in new[] { false, true })
        {
            Assert.Equal(preset.Background, ThemeColors.Resolve(ThemeColor.Background, preset, dark));
            Assert.Equal(preset.TextPrimary, ThemeColors.Resolve(ThemeColor.Text, preset, dark));
            Assert.Equal(preset.Stroke, ThemeColors.Resolve(ThemeColor.Stroke, preset, dark));
            Assert.Equal(preset.Accent, ThemeColors.Resolve(ThemeColor.Accent, preset, dark));
        }
    }

    [Fact]
    public void Windows_標準のアクセントは_システムの色から明暗に合う濃さを選ぶ()
    {
        Assert.Null(ThemeColors.Resolve(ThemeColor.Accent, ColorPresets.Default, false));
        Assert.Equal("SystemAccentColorDark1", ThemeColors.AccentResourceKey(false));
        Assert.Equal("SystemAccentColorLight2", ThemeColors.AccentResourceKey(true));
    }

    /// <summary>
    /// アプリ全体のリソースから直接取ると Windows の明暗の色になる。
    /// Calendar.App はテストから参照できないため、ソースに直接の取得が無いことで確かめる。
    /// </summary>
    [Fact]
    public void 画面のコードは_ブラシをアプリ全体のリソースから直接取らない()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var files = Directory.GetFiles(Path.Combine(root, "src", "Calendar.App"), "*.cs");

        Assert.NotEmpty(files);
        Assert.Empty(files
            .Where(f => Regex.IsMatch(File.ReadAllText(f), @"Current\.Resources\[""\w+Brush""\]"))
            .Select(Path.GetFileName));
    }

    /// <summary>半透明の色（#AARRGGBB）を背景に重ねた色にする。</summary>
    private static string Opaque(string hex, string background) => hex.Length == 7
        ? hex
        : ColorMath.Mix(background, "#" + hex[3..], Convert.ToInt32(hex.Substring(1, 2), 16) / 255.0);
}