using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace Calendar.Core.Services;

/// <summary>通知（トースト）に出す内容の組み立て。表示は App 側の <c>AlarmNotifier</c>。</summary>
public static class AlarmToast
{
    private const string LaunchPrefix = "date=";
    private const string DateFormat = "yyyy-MM-dd";

    public static string Title(AlarmNotice notice) =>
        string.IsNullOrWhiteSpace(notice.Occurrence.Summary) ? "(タイトルなし)" : notice.Occurrence.Summary.Trim();

    /// <summary>予定の日時。日付は、今日・明日ならその言葉で出す。</summary>
    public static string When(AlarmNotice notice, DateOnly today)
    {
        var o = notice.Occurrence;
        var start = DateOnly.FromDateTime(o.Start.DateTime);
        if (o.IsAllDay)
        {
            var last = DateOnly.FromDateTime(o.End.DateTime).AddDays(-1);
            return last > start ? $"{Day(start)}〜{Day(last)} 終日" : $"{Day(start)} 終日";
        }

        var end = DateOnly.FromDateTime(o.End.DateTime);
        return o.End == o.Start ? $"{Day(start)} {o.Start:H:mm}"
            : end == start ? $"{Day(start)} {o.Start:H:mm} - {o.End:H:mm}"
            : $"{Day(start)} {o.Start:H:mm} - {Day(end)} {o.End:H:mm}";

        string Day(DateOnly d) => d == today ? "今日" : d == today.AddDays(1) ? "明日" : $"{d.Month}/{d.Day}";
    }

    /// <summary>
    /// トーストの XML。見落とさないよう、閉じるまで画面に残る形（reminder）にし、「閉じる」ボタンだけを付ける。
    /// </summary>
    public static string Xml(AlarmNotice notice, DateOnly today)
    {
        var lines = new[] { Title(notice), When(notice, today), notice.Occurrence.Location.Trim() }
            .Where(t => t.Length > 0)
            .Select(t => new XElement("text", Clean(t)));
        return new XElement("toast", new XAttribute("scenario", "reminder"),
            new XAttribute("launch", LaunchPrefix + notice.Occurrence.Start.ToString(DateFormat, CultureInfo.InvariantCulture)),
            new XElement("visual", new XElement("binding", new XAttribute("template", "ToastGeneric"), lines)),
            new XElement("actions", new XElement("action",
                new XAttribute("activationType", "system"),
                new XAttribute("arguments", "dismiss"),
                new XAttribute("content", "閉じる")))).ToString(SaveOptions.DisableFormatting);
    }

    /// <summary>通知のクリックで渡される引数から、開く日を取り出す。</summary>
    public static DateOnly? ParseLaunch(string? argument) =>
        argument is not null && argument.StartsWith(LaunchPrefix, StringComparison.Ordinal) &&
        DateOnly.TryParseExact(argument.AsSpan(LaunchPrefix.Length), DateFormat, CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var date)
            ? date
            : null;

    /// <summary>同じ予定の同じ回の通知を置き換えるための目印（64 文字以内）。</summary>
    public static string Tag(AlarmNotice notice) =>
        Ics.Fnv1a.Compute($"{notice.Occurrence.SourceId}|{notice.Occurrence.Uid}|{notice.Occurrence.Start.UtcTicks}").ToString("x16");

    /// <summary>XML に書けない制御文字を落とす（ICS にはそのまま入っていることがある）。</summary>
    private static string Clean(string text) =>
        new(text.Where(c => XmlConvert.IsXmlChar(c) || char.IsSurrogate(c)).ToArray());
}
