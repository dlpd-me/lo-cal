using Calendar.Core.Ics;
using Calendar.Core.Models;
using Xunit;

namespace Calendar.Core.Tests;

public class IcsContentLineTests
{
    [Fact]
    public void 折り返された行を連結して読む()
    {
        const string ics = "BEGIN:VCALENDAR\r\n" +
                           "DESCRIPTION:これは長い説明で\r\n" +
                           " 折り返されています\r\n" +
                           "END:VCALENDAR\r\n";

        var lines = IcsContentLineReader.Read(ics).ToList();
        var description = lines.Single(l => l.Name == "DESCRIPTION");

        Assert.Equal("これは長い説明で折り返されています", description.Value);
    }

    [Fact]
    public void TEXT型のエスケープを解除する()
    {
        var line = IcsContentLineReader.ParseLine(@"DESCRIPTION:1行目\n2行目\,カンマ\;セミコロン\\円");

        Assert.NotNull(line);
        Assert.Equal("1行目\n2行目,カンマ;セミコロン\\円", line!.TextValue);
    }

    [Fact]
    public void 引用符付きパラメータ内のセミコロンとコロンを区切りとしない()
    {
        var line = IcsContentLineReader.ParseLine("DTSTART;TZID=\"Asia/Tokyo;odd:name\":20260910T100000");

        Assert.NotNull(line);
        Assert.Equal("DTSTART", line!.Name);
        Assert.Equal("Asia/Tokyo;odd:name", line.Parameters["TZID"]);
        Assert.Equal("20260910T100000", line.Value);
    }

    [Fact]
    public void エスケープされたカンマでは値を分割しない()
    {
        var line = IcsContentLineReader.ParseLine(@"CATEGORIES:仕事\,重要,私用");

        Assert.NotNull(line);
        Assert.Equal(2, line!.ValueList.Count);
    }

    [Fact]
    public void 書き出した内容を読み戻せる()
    {
        var original = new CalendarEvent
        {
            Uid = "round-trip@example.local",
            Summary = "会議; 重要, テスト",
            Description = "1行目\n2行目",
            Location = "第1会議室",
            Start = CalDateTime.FromFloating(new DateTime(2026, 9, 10, 10, 0, 0)),
            End = CalDateTime.FromFloating(new DateTime(2026, 9, 10, 11, 0, 0)),
        };

        var text = IcsWriter.Write(new[] { original }, "テストカレンダー");
        var parsed = IcsParser.Parse(text).Events.Single();

        Assert.Equal(original.Uid, parsed.Uid);
        Assert.Equal(original.Summary, parsed.Summary);
        Assert.Equal(original.Description, parsed.Description);
        Assert.Equal(original.Location, parsed.Location);
        Assert.Equal(original.Start.Value, parsed.Start.Value);
        Assert.Equal(original.End.Value, parsed.End.Value);
    }

    [Fact]
    public void 長い値は折り返して書き出される()
    {
        var e = new CalendarEvent
        {
            Uid = "long@example.local",
            Summary = new string('あ', 200),
            Start = CalDateTime.FromFloating(new DateTime(2026, 9, 10, 10, 0, 0)),
            End = CalDateTime.FromFloating(new DateTime(2026, 9, 10, 11, 0, 0)),
        };

        var text = IcsWriter.Write(new[] { e });

        Assert.All(text.Split("\r\n"), line => Assert.True(line.Length <= 75));
        Assert.Equal(new string('あ', 200), IcsParser.Parse(text).Events.Single().Summary);
    }
}

public class IcsParserTests
{
    [Fact]
    public void 基本プロパティを解析する()
    {
        var ics = TestData.Calendar(
            "UID:event-001@example.local\r\n" +
            "DTSTAMP:20260901T000000Z\r\n" +
            "DTSTART:20260910T100000\r\n" +
            "DTEND:20260910T110000\r\n" +
            "SUMMARY:定例会議\r\n" +
            "DESCRIPTION:議事録あり\r\n" +
            "LOCATION:第1会議室\r\n" +
            "SEQUENCE:3\r\n" +
            "LAST-MODIFIED:20260905T120000Z\r\n" +
            "CATEGORIES:仕事,定例\r\n" +
            "STATUS:CONFIRMED\r\n" +
            "ORGANIZER:mailto:boss@example.local\r\n" +
            "ATTENDEE:mailto:me@example.local");

        var e = IcsParser.Parse(ics, "src1").Events.Single();

        Assert.Equal("event-001@example.local", e.Uid);
        Assert.Equal("定例会議", e.Summary);
        Assert.Equal("議事録あり", e.Description);
        Assert.Equal("第1会議室", e.Location);
        Assert.Equal(3, e.Sequence);
        Assert.Equal(new DateTime(2026, 9, 10, 10, 0, 0), e.Start.Value);
        Assert.Equal(new[] { "仕事", "定例" }, e.Categories);
        Assert.Equal("CONFIRMED", e.Status);
        Assert.Equal("mailto:boss@example.local", e.Organizer);
        Assert.Single(e.Attendees);
        Assert.Equal("src1", e.SourceId);
        Assert.NotNull(e.LastModified);
    }

    [Fact]
    public void 終日予定はDATE種別として扱われる()
    {
        var ics = TestData.Calendar(
            "UID:allday@example.local\r\nDTSTART;VALUE=DATE:20260910\r\nSUMMARY:終日");

        var e = IcsParser.Parse(ics).Events.Single();

        Assert.True(e.IsAllDay);
        Assert.Equal(CalDateTimeKind.Date, e.Start.Kind);
        // DTEND 省略時、終日予定は翌日 00:00 が既定（RFC 5545 §3.6.1）。
        Assert.Equal(new DateTime(2026, 9, 11), e.End.Value);
    }

    [Fact]
    public void DTEND省略時はDURATIONを加算する()
    {
        var ics = TestData.Calendar(
            "UID:dur@example.local\r\nDTSTART:20260910T100000\r\nDURATION:PT1H30M\r\nSUMMARY:1時間半");

        var e = IcsParser.Parse(ics).Events.Single();

        Assert.Equal(new DateTime(2026, 9, 10, 11, 30, 0), e.End.Value);
        Assert.Equal(TimeSpan.FromMinutes(90), e.Duration);
    }

    [Theory]
    [InlineData("P1W", 7 * 24 * 60)]
    [InlineData("P2D", 2 * 24 * 60)]
    [InlineData("PT45M", 45)]
    [InlineData("P1DT2H30M", 24 * 60 + 150)]
    public void DURATIONを解釈する(string text, int expectedMinutes)
    {
        Assert.True(IcsParser.TryParseDuration(text, out var duration));
        Assert.Equal(TimeSpan.FromMinutes(expectedMinutes), duration);
    }

    [Fact]
    public void UIDが無いVEVENTにも安定した生成UIDを与える()
    {
        var ics = TestData.Calendar("DTSTART:20260910T100000\r\nDTEND:20260910T110000\r\nSUMMARY:UIDなし");

        var first = IcsParser.Parse(ics).Events.Single();
        var second = IcsParser.Parse(ics).Events.Single();

        Assert.NotEmpty(first.Uid);
        Assert.Equal(first.Uid, second.Uid);
        Assert.Single(IcsParser.Parse(ics).Warnings);
    }

    [Fact]
    public void 未知のコンポーネントは読み飛ばす()
    {
        const string ics = "BEGIN:VCALENDAR\r\n" +
                           "VERSION:2.0\r\n" +
                           "BEGIN:VTODO\r\nUID:todo\r\nSUMMARY:ToDo\r\nEND:VTODO\r\n" +
                           "BEGIN:VEVENT\r\nUID:e1\r\nDTSTART:20260910T100000\r\n" +
                           "BEGIN:VALARM\r\nACTION:DISPLAY\r\nEND:VALARM\r\n" +
                           "SUMMARY:会議\r\nEND:VEVENT\r\n" +
                           "END:VCALENDAR\r\n";

        var events = IcsParser.Parse(ics).Events;

        Assert.Single(events);
        Assert.Equal("会議", events[0].Summary);
    }

    [Fact]
    public void 書き込み途中の不完全なファイルは解析エラーになる()
    {
        const string partial = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\n" +
                               "BEGIN:VEVENT\r\nUID:e1\r\nDTSTART:20260910T10";

        Assert.Throws<IcsParseException>(() => IcsParser.Parse(partial));
    }

    [Fact]
    public void VCALENDARが無い入力は解析エラーになる()
    {
        Assert.Throws<IcsParseException>(() => IcsParser.Parse("これはICSではありません\r\n"));
        Assert.Throws<IcsParseException>(() => IcsParser.Parse(string.Empty));
    }

    [Fact]
    public void VTIMEZONEのオフセットを取得する()
    {
        const string ics = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\n" +
                           "BEGIN:VTIMEZONE\r\nTZID:Custom/Zone\r\n" +
                           "BEGIN:STANDARD\r\nDTSTART:19700101T000000\r\n" +
                           "TZOFFSETFROM:+0900\r\nTZOFFSETTO:+0900\r\nEND:STANDARD\r\n" +
                           "END:VTIMEZONE\r\n" +
                           "BEGIN:VEVENT\r\nUID:e1\r\nDTSTART;TZID=Custom/Zone:20260910T100000\r\nEND:VEVENT\r\n" +
                           "END:VCALENDAR\r\n";

        var doc = IcsParser.Parse(ics);

        Assert.Equal(TimeSpan.FromHours(9), doc.TimeZoneOffsets["Custom/Zone"]);
    }

    [Fact]
    public void 数千件のVEVENTを実用的な速度で解析する()
    {
        var bodies = Enumerable.Range(0, 5000)
            .Select(i => TestData.SimpleEvent($"perf-{i}@example.local", summary: $"予定{i}"))
            .ToArray();
        var ics = TestData.Calendar(bodies);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var doc = IcsParser.Parse(ics);
        sw.Stop();

        Assert.Equal(5000, doc.Events.Count);
        Assert.True(sw.ElapsedMilliseconds < 3000, $"5000件の解析に {sw.ElapsedMilliseconds}ms かかりました。");
    }
}
