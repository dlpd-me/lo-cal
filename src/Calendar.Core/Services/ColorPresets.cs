using Calendar.Core.Models;

namespace Calendar.Core.Services;

/// <summary>
/// 選択できるカラーテーマのプリセット。
///
/// 既定の「Windows 標準」だけはテーマ設定（ライト / ダーク / システム）に従い、
/// 色は WinUI の既定に任せる。ほかのプリセットは明暗が固定で、
/// 背景・境界線・文字・アクセントまで指定する。
/// </summary>
public static class ColorPresets
{
    public const string DefaultId = "windows";

    public static ColorPreset Default => All[0];

    public static IReadOnlyList<ColorPreset> All { get; } = new[]
    {
        Windows(),
        GitHubLight(),
        GitHubDark(),
        VsCodeLight(),
        VsCodeDark(),
        TokyoNightLight(),
        TokyoNightDark(),
        Dracula(),
        LoCalLight(),
        LoCalDark(),
    };

    /// <summary>ID からプリセットを引く。未知の ID や null は既定へ落とす。</summary>
    public static ColorPreset Resolve(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return Default;
        }

        foreach (var preset in All)
        {
            if (string.Equals(preset.Id, id, StringComparison.OrdinalIgnoreCase))
            {
                return preset;
            }
        }

        return Default;
    }

    // ------------------------------------------------------------ プリセット

    /// <summary>現状の見た目。色は WinUI の既定に任せ、曜日と罫線だけ指定する。</summary>
    private static ColorPreset Windows() => new()
    {
        Id = DefaultId,
        Name = "Windows 標準",
        Base = PresetBase.FollowSetting,
        Saturday = "#4C8DD9",
        Sunday = "#E0574A",
        GridLine = "#D0D0D0",
        GridLineDark = "#5C5C5C",
        Palette = new PaletteColor[]
        {
            new("#0067C0", "ブルー"),
            new("#0F7B0F", "グリーン"),
            new("#C42B1C", "レッド"),
            new("#8764B8", "パープル"),
            new("#C77900", "オレンジ"),
            new("#00838F", "ティール"),
            new("#B146C2", "マゼンタ"),
            new("#5D5D5D", "グレー"),
            new("#2D7D9A", "スチールブルー"),
            new("#4C8B4C", "セージ"),
            new("#A4373A", "ブリック"),
            new("#7A5195", "プラム"),
            new("#8E6C1F", "ゴールド"),
            new("#A8D8EA", "パステルブルー"),
            new("#B7E4C7", "パステルグリーン"),
            new("#FFC9C9", "パステルピンク"),
            new("#FFE3A3", "パステルイエロー"),
            new("#D8C7F0", "パステルパープル"),
            new("#FFD4A8", "パステルオレンジ"),
        },
    };

    private static ColorPreset GitHubLight() => new()
    {
        Id = "github-light",
        Name = "GitHub ライト",
        Base = PresetBase.Light,
        Background = "#FFFFFF",
        Layer = "#F6F8FA",
        Stroke = "#D0D7DE",
        TextPrimary = "#1F2328",
        TextSecondary = "#656D76",
        Accent = "#0969DA",
        Saturday = "#0969DA",
        Sunday = "#CF222E",
        GridLine = "#D8DEE4",
        Palette = new PaletteColor[]
        {
            new("#0969DA", "ブルー"),
            new("#1A7F37", "グリーン"),
            new("#CF222E", "レッド"),
            new("#8250DF", "パープル"),
            new("#BC4C00", "オレンジ"),
            new("#1B7C83", "ティール"),
            new("#BF3989", "ピンク"),
            new("#9A6700", "イエロー"),
            new("#6E7781", "グレー"),
        },
    };

    private static ColorPreset GitHubDark() => new()
    {
        Id = "github-dark",
        Name = "GitHub ダーク",
        Base = PresetBase.Dark,
        Background = "#0D1117",
        Layer = "#161B22",
        Stroke = "#30363D",
        TextPrimary = "#E6EDF3",
        TextSecondary = "#8B949E",
        Accent = "#58A6FF",
        Saturday = "#58A6FF",
        Sunday = "#F85149",
        GridLine = "#30363D",
        Palette = new PaletteColor[]
        {
            new("#58A6FF", "ブルー"),
            new("#3FB950", "グリーン"),
            new("#F85149", "レッド"),
            new("#BC8CFF", "パープル"),
            new("#FFA657", "オレンジ"),
            new("#39C5CF", "ティール"),
            new("#F778BA", "ピンク"),
            new("#D29922", "イエロー"),
            new("#8B949E", "グレー"),
        },
    };

    private static ColorPreset VsCodeLight() => new()
    {
        Id = "vscode-light",
        Name = "VS Code ライト",
        Base = PresetBase.Light,
        Background = "#FFFFFF",
        Layer = "#F3F3F3",
        Stroke = "#E0E0E0",
        TextPrimary = "#333333",
        TextSecondary = "#616161",
        Accent = "#005FB8",
        Saturday = "#0451A5",
        Sunday = "#CD3131",
        GridLine = "#E0E0E0",
        Palette = new PaletteColor[]
        {
            new("#0451A5", "ブルー"),
            new("#098658", "グリーン"),
            new("#CD3131", "レッド"),
            new("#AF00DB", "パープル"),
            new("#B45309", "オレンジ"),
            new("#0E7490", "ティール"),
            new("#A31515", "ブラウン"),
            new("#8F5E15", "イエロー"),
            new("#616161", "グレー"),
        },
    };

    private static ColorPreset VsCodeDark() => new()
    {
        Id = "vscode-dark",
        Name = "VS Code ダーク",
        Base = PresetBase.Dark,
        Background = "#1E1E1E",
        Layer = "#252526",
        Stroke = "#3C3C3C",
        TextPrimary = "#D4D4D4",
        TextSecondary = "#9D9D9D",
        Accent = "#0E70C0",
        Saturday = "#569CD6",
        Sunday = "#F44747",
        GridLine = "#3C3C3C",
        Palette = new PaletteColor[]
        {
            new("#569CD6", "ブルー"),
            new("#6A9955", "グリーン"),
            new("#F44747", "レッド"),
            new("#C586C0", "パープル"),
            new("#CE9178", "オレンジ"),
            new("#4EC9B0", "ティール"),
            new("#DCDCAA", "イエロー"),
            new("#9CDCFE", "ライトブルー"),
            new("#9D9D9D", "グレー"),
        },
    };

    private static ColorPreset TokyoNightLight() => new()
    {
        Id = "tokyonight-light",
        Name = "Tokyo Night ライト",
        Base = PresetBase.Light,
        Background = "#E1E2E7",
        Layer = "#D5D6DB",
        Stroke = "#C1C2C7",
        TextPrimary = "#343B58",
        TextSecondary = "#6172B0",
        Accent = "#34548A",
        Saturday = "#34548A",
        Sunday = "#8C4351",
        GridLine = "#C1C2C7",
        Palette = new PaletteColor[]
        {
            new("#34548A", "ブルー"),
            new("#0F4B6E", "シアン"),
            new("#385F0D", "グリーン"),
            new("#5A4A78", "パープル"),
            new("#8C4351", "レッド"),
            new("#965027", "オレンジ"),
            new("#8F5E15", "イエロー"),
            new("#6172B0", "グレー"),
        },
    };

    private static ColorPreset TokyoNightDark() => new()
    {
        Id = "tokyonight-dark",
        Name = "Tokyo Night ダーク",
        Base = PresetBase.Dark,
        Background = "#1A1B26",
        Layer = "#16161E",
        Stroke = "#292E42",
        TextPrimary = "#C0CAF5",
        TextSecondary = "#787C99",
        Accent = "#7AA2F7",
        Saturday = "#7AA2F7",
        Sunday = "#F7768E",
        GridLine = "#2F344D",
        Palette = new PaletteColor[]
        {
            new("#7AA2F7", "ブルー"),
            new("#7DCFFF", "シアン"),
            new("#9ECE6A", "グリーン"),
            new("#BB9AF7", "パープル"),
            new("#F7768E", "レッド"),
            new("#FF9E64", "オレンジ"),
            new("#E0AF68", "イエロー"),
            new("#787C99", "グレー"),
        },
    };

    private static ColorPreset Dracula() => new()
    {
        Id = "dracula",
        Name = "Dracula",
        Base = PresetBase.Dark,
        Background = "#282A36",
        Layer = "#21222C",
        Stroke = "#44475A",
        TextPrimary = "#F8F8F2",
        TextSecondary = "#8B95C4",
        Accent = "#BD93F9",
        Saturday = "#8BE9FD",
        Sunday = "#FF5555",
        GridLine = "#44475A",
        Palette = new PaletteColor[]
        {
            new("#BD93F9", "パープル"),
            new("#FF79C6", "ピンク"),
            new("#8BE9FD", "シアン"),
            new("#50FA7B", "グリーン"),
            new("#FFB86C", "オレンジ"),
            new("#FF5555", "レッド"),
            new("#F1FA8C", "イエロー"),
            new("#6272A4", "コメント"),
        },
    };

    /// <summary>
    /// dlpd.me の Lo-Cal 紹介ページの配色を明るい背景へ置き換えたもの。紙色の背景に夜の紺紫の文字、
    /// 補足の文字はアプリアイコン「Lo-Cal ライト」の灰紫。柿色（#EE7A3E）は紙色の上では文字・線として弱い（2.5:1）ため、
    /// アクセントは濃い柿色にする。
    /// </summary>
    private static ColorPreset LoCalLight() => new()
    {
        Id = "lo-cal-light",
        Name = "Lo-Cal ライト",
        Base = PresetBase.Light,
        Background = "#F5F0E6",
        Layer = "#FDFAF2",
        Stroke = "#DCD3C2",
        TextPrimary = "#23223A",
        TextSecondary = "#696A8A",
        Accent = "#C85A1E",
        Saturday = "#3F5873",
        Sunday = "#B8323F",
        GridLine = "#DCD3C2",
        Palette = new PaletteColor[]
        {
            new("#C85A1E", "柿色"),
            new("#3F5873", "紺"),
            new("#B8323F", "ローズ"),
            new("#2F7D5B", "グリーン"),
            new("#6B55A8", "パープル"),
            new("#9A7418", "マスタード"),
            new("#1F7A85", "ティール"),
            new("#A8467E", "ピンク"),
            new("#696A8A", "灰紫"),
        },
    };

    /// <summary>
    /// dlpd.me の Lo-Cal 紹介ページそのものの配色（コンセプト「夜の部屋で聴く lo-fi」）。
    /// 紺紫の背景に柿色と空色。日曜・祝日はアクセントの柿色と分けるため、紹介ページに無い赤系（ローズ）を足す。
    /// </summary>
    private static ColorPreset LoCalDark() => new()
    {
        Id = "lo-cal-dark",
        Name = "Lo-Cal ダーク",
        Base = PresetBase.Dark,
        Background = "#23223A",
        Layer = "#2E2D4A",
        Stroke = "#4A4970",
        TextPrimary = "#EEE9DD",
        TextSecondary = "#A7AABF",
        Accent = "#EE7A3E",
        Saturday = "#92B7DF",
        Sunday = "#F2727F",
        GridLine = "#4A4970",
        Palette = new PaletteColor[]
        {
            new("#EE7A3E", "柿色"),
            new("#92B7DF", "空色"),
            new("#F2727F", "ローズ"),
            new("#7CC7A4", "ミント"),
            new("#B9A3E3", "ラベンダー"),
            new("#E3C16F", "マスタード"),
            new("#5FB8C2", "ティール"),
            new("#E89AC7", "ピンク"),
            new("#A7AABF", "グレー"),
        },
    };
}
