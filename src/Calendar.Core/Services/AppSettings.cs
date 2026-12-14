using System.Text.Json;
using System.Text.Json.Serialization;
using Calendar.Core.Models;

namespace Calendar.Core.Services;

public enum AppTheme
{
    System,
    Light,
    Dark,
}

public sealed class WindowPlacement
{
    public int X { get; set; }

    public int Y { get; set; }

    public int Width { get; set; } = 1200;

    public int Height { get; set; } = 780;

    public bool IsMaximized { get; set; }
}

/// <summary>永続化するカレンダー設定。</summary>
public sealed class CalendarSourceSetting
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>マスタ ICS のパス（アプリ管理）。</summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>購読する外部 ICS ファイルのパス。</summary>
    public string? WatchPath { get; set; }

    public CalendarUpdateMode UpdateMode { get; set; } = CalendarUpdateMode.Incremental;

    /// <summary>最後に取り込んだ購読ファイルの内容ハッシュ。</summary>
    public ulong LastImportHash { get; set; }

    /// <summary>最後に取り込んだ購読ファイルの更新日時とサイズ（読み取り前の一次判定用）。</summary>
    public DateTime LastImportWriteUtc { get; set; }

    public long LastImportLength { get; set; } = -1;

    public string ColorHex { get; set; } = "#0067C0";

    public bool IsVisible { get; set; } = true;

    public bool IsHolidayCalendar { get; set; }

    public static CalendarSourceSetting From(CalendarSource source) => new()
    {
        Id = source.Id,
        Name = source.Name,
        Path = source.Path,
        WatchPath = source.WatchPath,
        UpdateMode = source.UpdateMode,
        LastImportHash = source.LastImportHash,
        LastImportWriteUtc = source.LastImportWriteUtc,
        LastImportLength = source.LastImportLength,
        ColorHex = source.ColorHex,
        IsVisible = source.IsVisible,
        IsHolidayCalendar = source.IsHolidayCalendar,
    };

    public CalendarSource ToSource() => new()
    {
        Id = string.IsNullOrEmpty(Id) ? CalendarSource.NewId() : Id,
        Name = Name,
        Path = Path,
        WatchPath = string.IsNullOrWhiteSpace(WatchPath) ? null : WatchPath,
        UpdateMode = UpdateMode,
        LastImportHash = LastImportHash,
        LastImportWriteUtc = LastImportWriteUtc,
        LastImportLength = LastImportLength,
        ColorHex = ColorHex,
        IsVisible = IsVisible,
        IsHolidayCalendar = IsHolidayCalendar,
    };
}

/// <summary>
/// フォントの選択肢。未インストールのフォントを指定しても XAML 側で代替が使われるため、
/// 一覧はインストール状況に関わらず固定でよい。
/// </summary>
public static class FontOptions
{
    /// <summary>UI の既定フォント。</summary>
    public const string DefaultUi = "Noto Sans JP";

    /// <summary>予定の既定フォント。UI より字面が大きく、小さな文字でも読みやすい。</summary>
    public const string DefaultEvent = "Yu Gothic UI";

    /// <summary>「システム既定」を表す値。空文字なら XAML の既定フォントに任せる。</summary>
    public const string System = "";

    public static IReadOnlyList<string> Families { get; } = new[]
    {
        DefaultUi,
        DefaultEvent,
        "Meiryo UI",
        "MS UI Gothic",
        "BIZ UDPGothic",
        "Segoe UI",
    };

    /// <summary>設定値を正規化する。空や空白ならシステム既定として扱う。</summary>
    public static string Normalize(string? family) =>
        string.IsNullOrWhiteSpace(family) ? System : family.Trim();
}

public sealed class AppSettings
{
    public List<CalendarSourceSetting> Sources { get; set; } = new();

    public AppTheme Theme { get; set; } = AppTheme.System;

    public WindowPlacement? Window { get; set; }

    /// <summary>右ペイン（スケジュール一覧）の幅。</summary>
    public double SidePaneWidth { get; set; } = 300;

    /// <summary>カラーテーマのプリセット ID。未知の値は既定へ落とす。</summary>
    public string ColorPresetId { get; set; } = ColorPresets.DefaultId;

    /// <summary>右ペイン（スケジュール一覧）を表示するか。上部のボタンで切り替える。</summary>
    public bool ShowSidePane { get; set; } = true;

    /// <summary>下部のステータスバーを表示するか。</summary>
    public bool ShowStatusBar { get; set; } = true;

    /// <summary>
    /// OS 標準のタイトルバーではなく、コマンドバーを兼ねた独自のタイトルバーを使うか。
    /// 独自タイトルバーはカラーテーマに追従する。
    /// </summary>
    public bool UseCustomTitleBar { get; set; } = true;

    /// <summary>
    /// 通知領域に常駐するか。常駐中はメインウィンドウを閉じてもアプリは終了せず、
    /// 通知領域のアイコンからミニカレンダーとメインウィンドウを開ける。
    /// </summary>
    public bool ResideInTray { get; set; } = true;

    /// <summary>ウィンドウのアイコン（<see cref="AppIcons"/> の ID）。未知の値は既定へ落とす。</summary>
    public string AppIconId { get; set; } = AppIcons.DefaultId;

    /// <summary>画面全体（UI）のフォント。</summary>
    public string UiFontFamily { get; set; } = FontOptions.DefaultUi;

    /// <summary>予定の表示に使うフォント。UI とは別に選べるようにする。</summary>
    public string EventFontFamily { get; set; } = FontOptions.DefaultEvent;

    /// <summary>件名のキーワードによる色分け規則。上から順に評価する。</summary>
    public List<KeywordColorRule> KeywordColors { get; set; } = new();

    /// <summary>CATEGORIES による色分け規則。上から順に評価する。</summary>
    public List<CategoryColorRule> CategoryColors { get; set; } = new();

    public int PollIntervalSeconds { get; set; } = 30;
}

/// <summary>設定 JSON の読み書き。書き込みは一時ファイル経由で置換する。</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public SettingsStore(string? directory = null)
    {
        Directory = directory ?? DefaultDirectory;
    }

    public static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Calendar");

    public string Directory { get; }

    public string SettingsPath => Path.Combine(Directory, "settings.json");

    public string CalendarsDirectory => Path.Combine(Directory, "calendars");

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath))
            {
                return new AppSettings();
            }

            var json = File.ReadAllText(SettingsPath);
            return JsonSerializer.Deserialize<AppSettings>(json, Options) ?? new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // 壊れた設定で起動不能にしない。
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        System.IO.Directory.CreateDirectory(Directory);

        var json = JsonSerializer.Serialize(settings, Options);
        var temp = SettingsPath + ".tmp";
        File.WriteAllText(temp, json);

        if (File.Exists(SettingsPath))
        {
            File.Replace(temp, SettingsPath, null);
        }
        else
        {
            File.Move(temp, SettingsPath);
        }
    }
}
