using System.Text.RegularExpressions;
using Calendar.Core.Models;
using Calendar.Core.Services;
using Xunit;

namespace Calendar.Core.Tests;

/// <summary>カラーテーマのプリセット定義と、設定への保存。</summary>
public class ColorPresetTests
{
    private static readonly Regex Hex = new("^#[0-9A-Fa-f]{6}$", RegexOptions.Compiled);

    public static TheoryData<string> PresetIds()
    {
        var data = new TheoryData<string>();
        foreach (var preset in ColorPresets.All)
        {
            data.Add(preset.Id);
        }

        return data;
    }

    [Fact]
    public void 既定は_Windows_標準で色は_WinUI_に任せる()
    {
        var preset = ColorPresets.Default;

        Assert.Equal(ColorPresets.DefaultId, preset.Id);
        Assert.Equal(PresetBase.FollowSetting, preset.Base);
        Assert.Null(preset.Background);
        Assert.Null(preset.Accent);
    }

    [Fact]
    public void 未知の_ID_や空文字は既定へ落ちる()
    {
        Assert.Equal(ColorPresets.DefaultId, ColorPresets.Resolve(null).Id);
        Assert.Equal(ColorPresets.DefaultId, ColorPresets.Resolve(string.Empty).Id);
        Assert.Equal(ColorPresets.DefaultId, ColorPresets.Resolve("no-such-preset").Id);
    }

    [Fact]
    public void 要望のあったテーマが揃っている()
    {
        var ids = ColorPresets.All.Select(p => p.Id).ToArray();

        Assert.Equal(
            new[]
            {
                "windows", "github-light", "github-dark", "vscode-light", "vscode-dark",
                "tokyonight-light", "tokyonight-dark", "dracula", "lo-cal-light", "lo-cal-dark",
            },
            ids);
    }

    [Theory]
    [InlineData("lo-cal-light")]
    [InlineData("lo-cal-dark")]
    public void Lo_Cal_のテーマは文字と曜日の色が背景に対して読める(string id)
    {
        var preset = ColorPresets.Resolve(id);

        // 本文は WCAG AA（4.5:1）、補足の文字・曜日・アクセントは大きな文字の基準（3:1）を満たす。
        Assert.True(ColorMath.ContrastRatio(preset.TextPrimary!, preset.Background!) >= 4.5);
        Assert.True(ColorMath.ContrastRatio(preset.TextSecondary!, preset.Background!) >= 4.5);
        foreach (var hex in new[] { preset.Saturday, preset.Sunday, preset.Accent! })
        {
            Assert.True(ColorMath.ContrastRatio(hex, preset.Background!) >= 3, $"{id}: {hex}");
        }

        // 日曜・祝日はアクセント（今日の印など）と別の色にする。
        Assert.NotEqual(preset.Accent, preset.Sunday);
        Assert.Equal(preset.Palette.Count, preset.Palette.Select(c => c.Hex).Distinct().Count());
    }

    [Fact]
    public void ID_は重複しない()
    {
        var ids = ColorPresets.All.Select(p => p.Id).ToArray();

        Assert.Equal(ids.Length, ids.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Theory]
    [MemberData(nameof(PresetIds))]
    public void 色の指定はすべて有効な_16_進表記(string id)
    {
        var preset = ColorPresets.Resolve(id);

        foreach (var hex in new[]
                 {
                     preset.Saturday, preset.Sunday, preset.GridLine, preset.GridLineDark,
                     preset.Background, preset.Layer, preset.Stroke,
                     preset.TextPrimary, preset.TextSecondary, preset.Accent,
                 })
        {
            if (hex is not null)
            {
                Assert.Matches(Hex, hex);
            }
        }

        Assert.NotEmpty(preset.Palette);
        Assert.All(preset.Palette, c => Assert.Matches(Hex, c.Hex));
        Assert.All(preset.Palette, c => Assert.False(string.IsNullOrWhiteSpace(c.Name)));
    }

    [Theory]
    [MemberData(nameof(PresetIds))]
    public void 明暗が固定のテーマは背景と文字色を持つ(string id)
    {
        var preset = ColorPresets.Resolve(id);
        if (preset.Base == PresetBase.FollowSetting)
        {
            return;
        }

        Assert.NotNull(preset.Background);
        Assert.NotNull(preset.TextPrimary);
        Assert.NotNull(preset.Accent);
    }

    [Fact]
    public void 罫線色はテーマ設定に従うときだけ明暗で変わる()
    {
        var windows = ColorPresets.Resolve("windows");
        Assert.NotEqual(windows.ResolveGridLine(isDark: false), windows.ResolveGridLine(isDark: true));

        var dracula = ColorPresets.Resolve("dracula");
        Assert.Equal(dracula.ResolveGridLine(isDark: false), dracula.ResolveGridLine(isDark: true));
    }

    [Fact]
    public void 明暗の判定はプリセットが優先される()
    {
        Assert.True(ColorPresets.Resolve("github-dark").IsDark(settingIsDark: false));
        Assert.False(ColorPresets.Resolve("github-light").IsDark(settingIsDark: true));

        var windows = ColorPresets.Resolve("windows");
        Assert.True(windows.IsDark(settingIsDark: true));
        Assert.False(windows.IsDark(settingIsDark: false));
    }
}

/// <summary>カラーテーマの選択が設定へ保存されること。</summary>
[Collection(FileWatchCollection.Name)]
public class ColorPresetSettingsTests
{
    private static CalendarService CreateService(TempDirectory dir) =>
        new(new SettingsStore(dir.Path), new CalendarStore(TestData.TokyoResolver()));

    [Fact]
    public void 選んだカラーテーマは次回起動へ引き継がれる()
    {
        using var dir = new TempDirectory();

        using (var service = CreateService(dir))
        {
            service.LoadSettings();
            Assert.Equal(ColorPresets.DefaultId, service.ColorPresetId);

            service.ColorPresetId = "dracula";
        }

        using var reopened = CreateService(dir);
        reopened.LoadSettings();

        Assert.Equal("dracula", reopened.ColorPresetId);
        Assert.Equal("#282A36", reopened.ColorPreset.Background);
    }

    [Fact]
    public void 未知のカラーテーマが保存されていても既定で動く()
    {
        using var dir = new TempDirectory();
        using var service = CreateService(dir);
        service.LoadSettings();

        service.ColorPresetId = "no-such-preset";

        Assert.Equal(ColorPresets.DefaultId, service.ColorPresetId);
    }

    [Fact]
    public async Task 新規カレンダーの色はカラーテーマのパレットから割り当てる()
    {
        using var dir = new TempDirectory();
        using var service = CreateService(dir);
        await service.InitializeAsync();
        service.ColorPresetId = "dracula";

        var created = await service.AddCalendarAsync("個人用");

        Assert.Contains(created.ColorHex, ColorPresets.Resolve("dracula").Palette.Select(c => c.Hex));
    }
}
