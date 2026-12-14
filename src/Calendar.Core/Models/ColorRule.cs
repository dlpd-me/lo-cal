namespace Calendar.Core.Models;

/// <summary>キーワードの照合方法。</summary>
public enum KeywordMatch
{
    /// <summary>件名にキーワードを含む。</summary>
    Contains,

    /// <summary>件名がキーワードで始まる。</summary>
    StartsWith,

    /// <summary>件名がキーワードで終わる。</summary>
    EndsWith,
}

/// <summary>件名のキーワードで色を割り当てる規則。</summary>
public sealed class KeywordColorRule
{
    public string Keyword { get; set; } = string.Empty;

    public KeywordMatch Match { get; set; } = KeywordMatch.Contains;

    public string ColorHex { get; set; } = "#0067C0";

    public bool Matches(string summary)
    {
        if (string.IsNullOrWhiteSpace(Keyword) || string.IsNullOrEmpty(summary))
        {
            return false;
        }

        return Match switch
        {
            KeywordMatch.StartsWith => summary.StartsWith(Keyword, StringComparison.OrdinalIgnoreCase),
            KeywordMatch.EndsWith => summary.EndsWith(Keyword, StringComparison.OrdinalIgnoreCase),
            _ => summary.Contains(Keyword, StringComparison.OrdinalIgnoreCase),
        };
    }
}

/// <summary>CATEGORIES の値で色を割り当てる規則。</summary>
public sealed class CategoryColorRule
{
    public string Category { get; set; } = string.Empty;

    public string ColorHex { get; set; } = "#0067C0";

    public bool Matches(IReadOnlyList<string> categories)
    {
        if (string.IsNullOrWhiteSpace(Category))
        {
            return false;
        }

        for (var i = 0; i < categories.Count; i++)
        {
            if (string.Equals(categories[i], Category, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
