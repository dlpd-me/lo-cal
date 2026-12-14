using Calendar.Core.Ics;
using Calendar.Core.Models;
using Xunit;

namespace Calendar.Core.Tests;

public class TimeZoneTests
{
    [Fact]
    public void UTC日時はローカルへ変換される()
    {
        var resolver = TestData.TokyoResolver();
        var utc = CalDateTime.Parse("20260910T010000Z", null);

        var local = resolver.ToLocal(utc);

        // 01:00Z は JST では同日 10:00。
        Assert.Equal(new DateTime(2026, 9, 10, 10, 0, 0), local.DateTime);
        Assert.Equal(TimeSpan.FromHours(9), local.Offset);
    }

    [Fact]
    public void UTC日時は日付をまたぐ場合も正しく変換される()
    {
        var resolver = TestData.TokyoResolver();

        var local = resolver.ToLocal(CalDateTime.Parse("20260910T220000Z", null));

        // 22:00Z は JST では翌日 07:00。ここがずれると要求 2.8 を満たさない。
        Assert.Equal(new DateTime(2026, 9, 11, 7, 0, 0), local.DateTime);
    }

    [Fact]
    public void TZID付き日時は指定タイムゾーンとして解釈される()
    {
        var resolver = TestData.TokyoResolver();
        var parameters = new Dictionary<string, string> { ["TZID"] = "America/New_York" };

        var value = CalDateTime.Parse("20260910T090000", parameters);
        var local = resolver.ToLocal(value);

        Assert.Equal(CalDateTimeKind.Zoned, value.Kind);
        // 9/10 09:00 EDT(-04:00) = 13:00Z = JST 22:00。
        Assert.Equal(new DateTime(2026, 9, 10, 22, 0, 0), local.DateTime);
    }

    [Fact]
    public void 終日予定は日付がずれない()
    {
        var resolver = TestData.TokyoResolver();
        var parameters = new Dictionary<string, string> { ["VALUE"] = "DATE" };

        var value = CalDateTime.Parse("20260910", parameters);
        var local = resolver.ToLocal(value);

        Assert.True(value.IsDate);
        Assert.Equal(new DateTime(2026, 9, 10, 0, 0, 0), local.DateTime);
    }

    [Fact]
    public void 浮動時刻はローカル時刻として扱う()
    {
        var resolver = TestData.TokyoResolver();

        var value = CalDateTime.Parse("20260910T100000", null);
        var local = resolver.ToLocal(value);

        Assert.Equal(CalDateTimeKind.Floating, value.Kind);
        Assert.Equal(new DateTime(2026, 9, 10, 10, 0, 0), local.DateTime);
    }

    [Fact]
    public void 解決できないTZIDはVTIMEZONEのオフセットで補う()
    {
        var resolver = TestData.TokyoResolver();
        resolver.RegisterFallbackOffset("Custom/Zone", TimeSpan.FromHours(2));

        var local = resolver.ToLocal(CalDateTime.FromZoned(new DateTime(2026, 9, 10, 10, 0, 0), "Custom/Zone"));

        // +02:00 の 10:00 = 08:00Z = JST 17:00。
        Assert.Equal(new DateTime(2026, 9, 10, 17, 0, 0), local.DateTime);
    }

    [Fact]
    public void 解決できないTZIDでもローカル時刻として表示を継続する()
    {
        var resolver = TestData.TokyoResolver();

        var local = resolver.ToLocal(CalDateTime.FromZoned(new DateTime(2026, 9, 10, 10, 0, 0), "No/Such_Zone"));

        Assert.Equal(new DateTime(2026, 9, 10, 10, 0, 0), local.DateTime);
        Assert.Contains("No/Such_Zone", resolver.UnresolvedTimeZoneIds);
    }

    [Fact]
    public void ニューヨーク環境でもUTC予定の日付がずれない()
    {
        var resolver = new TimeZoneResolver(TestData.NewYork);

        var local = resolver.ToLocal(CalDateTime.Parse("20260910T010000Z", null));

        // 01:00Z は EDT(-04:00) では前日 21:00。
        Assert.Equal(new DateTime(2026, 9, 9, 21, 0, 0), local.DateTime);
    }
}
