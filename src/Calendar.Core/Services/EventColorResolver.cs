using Calendar.Core.Models;

namespace Calendar.Core.Services;

/// <summary>
/// 予定の表示色を決める。優先順位は キーワード → カテゴリ → カレンダー色。
/// キーワードとカテゴリは設定した順に評価し、最初に一致した規則を採用する。
/// </summary>
public sealed class EventColorResolver
{
    private readonly IReadOnlyList<KeywordColorRule> _keywordRules;
    private readonly IReadOnlyList<CategoryColorRule> _categoryRules;

    public EventColorResolver(
        IReadOnlyList<KeywordColorRule>? keywordRules = null,
        IReadOnlyList<CategoryColorRule>? categoryRules = null)
    {
        _keywordRules = keywordRules ?? Array.Empty<KeywordColorRule>();
        _categoryRules = categoryRules ?? Array.Empty<CategoryColorRule>();
    }

    public bool HasRules => _keywordRules.Count > 0 || _categoryRules.Count > 0;

    /// <summary>予定に適用する色を返す。該当する規則がなければ <paramref name="calendarColorHex"/>。</summary>
    public string Resolve(CalendarEvent calendarEvent, string calendarColorHex)
    {
        ArgumentNullException.ThrowIfNull(calendarEvent);

        foreach (var rule in _keywordRules)
        {
            if (rule.Matches(calendarEvent.Summary))
            {
                return rule.ColorHex;
            }
        }

        foreach (var rule in _categoryRules)
        {
            if (rule.Matches(calendarEvent.Categories))
            {
                return rule.ColorHex;
            }
        }

        return calendarColorHex;
    }

    public string Resolve(EventOccurrence occurrence, string calendarColorHex) =>
        Resolve(occurrence.Event, calendarColorHex);
}
