namespace Calendar.Core.Models;

/// <summary>プリセットが前提とする明暗。</summary>
public enum PresetBase
{
    /// <summary>テーマ設定（ライト / ダーク / システム）に従う。</summary>
    FollowSetting,

    Light,

    Dark,
}

/// <summary>予定の色として選べる 1 色。</summary>
/// <param name="Hex">`#RRGGBB` 形式の色。</param>
/// <param name="Name">設定画面に出す表示名。</param>
public sealed record PaletteColor(string Hex, string Name);

/// <summary>
/// カラーテーマのプリセット 1 件。
///
/// アプリが自分で描く色（曜日・祝日・罫線）と、WinUI のテーマリソースへ流し込む色
/// （背景・レイヤー・境界線・文字・アクセント）をひとまとめにする。
/// リソースへ流す色を null にすると、その項目は WinUI の既定のままになる。
/// </summary>
public sealed class ColorPreset
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    /// <summary>プリセット自体が明暗を決めるか、テーマ設定に従うか。</summary>
    public PresetBase Base { get; init; } = PresetBase.FollowSetting;

    /// <summary>ウィンドウの背景。null なら WinUI 既定。</summary>
    public string? Background { get; init; }

    /// <summary>右ペインやカードなど、一段持ち上げた面の背景。</summary>
    public string? Layer { get; init; }

    /// <summary>境界線・区切り線。</summary>
    public string? Stroke { get; init; }

    public string? TextPrimary { get; init; }

    public string? TextSecondary { get; init; }

    /// <summary>今日のマーカー・選択枠・ボタンなどに使う強調色。null ならシステムのアクセント。</summary>
    public string? Accent { get; init; }

    /// <summary>土曜の日付色。</summary>
    public required string Saturday { get; init; }

    /// <summary>日曜・祝日の日付色。祝日セルの背景もこの色を薄く敷く。</summary>
    public required string Sunday { get; init; }

    /// <summary>週・日表示の罫線。</summary>
    public required string GridLine { get; init; }

    /// <summary>
    /// <see cref="Base"/> が <see cref="PresetBase.FollowSetting"/> のときの、ダーク時の罫線。
    /// 明暗が固定のプリセットでは使わない。
    /// </summary>
    public string? GridLineDark { get; init; }

    /// <summary>予定の色として選べる候補。</summary>
    public required IReadOnlyList<PaletteColor> Palette { get; init; }

    /// <summary>実効の罫線色。テーマ設定に従うプリセットだけ明暗で切り替える。</summary>
    public string ResolveGridLine(bool isDark) =>
        Base == PresetBase.FollowSetting && isDark ? GridLineDark ?? GridLine : GridLine;

    /// <summary>このプリセットで画面をダーク表示にするか。</summary>
    public bool IsDark(bool settingIsDark) => Base switch
    {
        PresetBase.Light => false,
        PresetBase.Dark => true,
        _ => settingIsDark,
    };
}
