using System.Text.Json;
using System.Text.Json.Serialization;
using Calendar.Core.Models;
using Calendar.Core.Services;
using Xunit;

namespace Calendar.Core.Tests;

/// <summary>設定 JSON の変換（ソース生成）が、これまでのリフレクションによる変換と同じ形で読み書きすること。</summary>
public class SettingsJsonTests
{
    private static readonly JsonSerializerOptions Reflection = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static AppSettings Sample() => new()
    {
        Sources =
        {
            new CalendarSourceSetting
            {
                Id = "a", Name = "仕事用", Path = @"C:\cal\a.ics", WatchPath = @"C:\in\a.ics",
                UpdateMode = Enum.GetValues<CalendarUpdateMode>()[^1], LastImportHash = ulong.MaxValue,
                LastImportWriteUtc = new DateTime(2026, 12, 1, 2, 3, 4, DateTimeKind.Utc), LastImportLength = 123,
                IsVisible = false, IsHolidayCalendar = true, RingImportedAlarms = false, ApplyDefaultAlarms = true,
            },
            new CalendarSourceSetting { Id = "b" },
        },
        Theme = AppTheme.Dark,
        Window = new WindowPlacement { X = -5, Y = 6, Width = 700, Height = 800, IsMaximized = true },
        SidePaneWidth = 321.5,
        KeywordColors = { new KeywordColorRule { Keyword = "重要", Match = KeywordMatch.StartsWith } },
        CategoryColors = { new CategoryColorRule { Category = "私用" } },
        DefaultTimedAlarmMinutes = new() { 5, 60 },
        DefaultAllDayAlarmMinutes = -900,
        LastAlarmCheckUtc = new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc),
        DeliveredAlarms = { new DeliveredAlarm { Key = "k", FireAtUtc = new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc) } },
    };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void 保存した内容はこれまでの形式と同じ(bool filled)
    {
        using var dir = new TempDirectory();
        var store = new SettingsStore(dir.Path);
        var settings = filled ? Sample() : new AppSettings();

        store.Save(settings);

        Assert.Equal(JsonSerializer.Serialize(settings, Reflection), File.ReadAllText(store.SettingsPath));
    }

    [Fact]
    public void これまでの形式で保存した設定を読める()
    {
        using var dir = new TempDirectory();
        var store = new SettingsStore(dir.Path);
        var json = JsonSerializer.Serialize(Sample(), Reflection);
        File.WriteAllText(store.SettingsPath, json);

        Assert.Equal(json, JsonSerializer.Serialize(store.Load(), Reflection));
    }

    [Fact]
    public void 書かれていない項目は既定値になる()
    {
        using var dir = new TempDirectory();
        var store = new SettingsStore(dir.Path);
        File.WriteAllText(store.SettingsPath, "{\"Theme\":\"Light\",\"未知の項目\":1}");

        var loaded = store.Load();

        Assert.Equal(AppTheme.Light, loaded.Theme);
        Assert.Equal(new AppSettings().DefaultTimedAlarmMinutes, loaded.DefaultTimedAlarmMinutes);
        Assert.True(loaded.ResideInTray);
        Assert.Empty(loaded.Sources);
    }
}
