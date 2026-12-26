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

    public bool RingImportedAlarms { get; set; } = true;

    public bool ApplyDefaultAlarms { get; set; }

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
        RingImportedAlarms = source.RingImportedAlarms,
        ApplyDefaultAlarms = source.ApplyDefaultAlarms,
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
        RingImportedAlarms = RingImportedAlarms,
        ApplyDefaultAlarms = ApplyDefaultAlarms,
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

/// <summary>出した通知の記録。</summary>
public sealed class DeliveredAlarm
{
    /// <summary>どの予定のどの回の、いつの通知か（<see cref="AlarmNotice.Key"/>）。</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>鳴らす時刻（UTC）。古い記録を捨てるのに使う。</summary>
    public DateTime FireAtUtc { get; set; }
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

    /// <summary>予定の通知を出すか。</summary>
    public bool NotificationsEnabled { get; set; } = true;

    /// <summary>時間指定の予定の既定の通知（開始の何分前か。最大 2 件）。</summary>
    public List<int> DefaultTimedAlarmMinutes { get; set; } = new() { 15 };

    /// <summary>終日の予定の既定の通知（当日 0:00 からの分。前日 9:00 は -900）。null なら通知しない。</summary>
    public int? DefaultAllDayAlarmMinutes { get; set; }

    /// <summary>通知を最後に確かめた時刻（UTC）。止まっていた間に過ぎた通知を、次の起動で拾うために持つ。</summary>
    public DateTime? LastAlarmCheckUtc { get; set; }

    /// <summary>出した通知。時計が戻されても、同じ通知を繰り返さないために持つ。</summary>
    public List<DeliveredAlarm> DeliveredAlarms { get; set; } = new();

    public int PollIntervalSeconds { get; set; } = 30;
}

/// <summary>
/// 設定 JSON の変換コード（ソース生成）。トリミングした発行物ではリフレクションによる変換が使えないため、
/// ビルド時に生成する。列挙値は名前で書き、null は書かない。
/// </summary>
[JsonSourceGenerationOptions(
    WriteIndented = true,
    UseStringEnumConverter = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext
{
}

/// <summary>設定 JSON の読み書き。書き込みは一時ファイル経由で置換する。</summary>
public sealed class SettingsStore
{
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
            return JsonSerializer.Deserialize(json, SettingsJsonContext.Default.AppSettings) ?? new AppSettings();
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

        var json = JsonSerializer.Serialize(settings, SettingsJsonContext.Default.AppSettings);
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
