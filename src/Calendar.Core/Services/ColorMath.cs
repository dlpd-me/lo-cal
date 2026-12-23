namespace Calendar.Core.Services;

/// <summary>
/// <c>#RRGGBB</c> 形式の色の計算。UI に依存しない判断（混ぜた色・コントラスト）を単体テストできるよう Core に置く。
/// </summary>
public static class ColorMath
{
    /// <summary><paramref name="baseHex"/> に <paramref name="overlayHex"/> を <paramref name="amount"/>（0〜1）の割合で混ぜる。</summary>
    public static string Mix(string baseHex, string overlayHex, double amount)
    {
        var (br, bg, bb) = Parse(baseHex);
        var (or, og, ob) = Parse(overlayHex);
        amount = Math.Clamp(amount, 0, 1);

        static byte Blend(byte b, byte o, double t) =>
            (byte)Math.Clamp(Math.Round(b + ((o - b) * t)), 0, 255);

        return Format(Blend(br, or, amount), Blend(bg, og, amount), Blend(bb, ob, amount));
    }

    /// <summary>WCAG 2 のコントラスト比（1〜21）。</summary>
    public static double ContrastRatio(string aHex, string bHex)
    {
        var a = RelativeLuminance(aHex);
        var b = RelativeLuminance(bHex);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    /// <summary>WCAG 2 の相対輝度（0〜1）。</summary>
    public static double RelativeLuminance(string hex)
    {
        var (r, g, b) = Parse(hex);

        static double Channel(byte value)
        {
            var c = value / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Channel(r)) + (0.7152 * Channel(g)) + (0.0722 * Channel(b));
    }

    /// <summary><c>#RRGGBB</c>（<c>#</c> は省略可）を読む。形式が違えば <see cref="FormatException"/>。</summary>
    public static (byte R, byte G, byte B) Parse(string hex)
    {
        var text = hex.Trim().TrimStart('#');
        if (text.Length != 6)
        {
            throw new FormatException($"#RRGGBB 形式ではありません: {hex}");
        }

        return (
            Convert.ToByte(text.Substring(0, 2), 16),
            Convert.ToByte(text.Substring(2, 2), 16),
            Convert.ToByte(text.Substring(4, 2), 16));
    }

    private static string Format(byte r, byte g, byte b) => $"#{r:X2}{g:X2}{b:X2}";
}
