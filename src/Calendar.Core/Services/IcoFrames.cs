namespace Calendar.Core.Services;

/// <summary>.ico ファイルの 1 フレーム。</summary>
/// <param name="Size">一辺のピクセル数（.ico の幅。0 は 256 として読む）。</param>
/// <param name="Offset">画像データの開始位置。</param>
/// <param name="Length">画像データの長さ。</param>
/// <param name="IsPng">データが PNG か（そうでなければ BMP の DIB）。</param>
public sealed record IcoFrame(int Size, int Offset, int Length, bool IsPng);

/// <summary>
/// .ico の中から、表示する大きさに合ったフレームを選ぶ。
///
/// WinUI の <c>BitmapImage</c> に .ico をそのまま渡すと、先頭のフレーム（このアプリの .ico では 256px）を読んで縮めるため、
/// 小さいサイズ用に描き分けたフレームが使われず、細部が滲む。表示する物理ピクセルの大きさのフレームを自分で選んで渡す。
/// </summary>
public static class IcoFrames
{
    /// <summary>.ico のフレームの一覧を読む。形式が違えば空。</summary>
    public static IReadOnlyList<IcoFrame> Read(ReadOnlySpan<byte> ico)
    {
        // ICONDIR: reserved(2) = 0, type(2) = 1（アイコン）, count(2)。続いて 16 バイトの ICONDIRENTRY が count 個。
        if (ico.Length < 6 || ico[0] != 0 || ico[1] != 0 || ico[2] != 1 || ico[3] != 0)
        {
            return Array.Empty<IcoFrame>();
        }

        var count = ico[4] | (ico[5] << 8);
        var frames = new List<IcoFrame>(count);
        for (var i = 0; i < count; i++)
        {
            var entry = 6 + (16 * i);
            if (entry + 16 > ico.Length)
            {
                break;
            }

            var size = ico[entry] == 0 ? 256 : ico[entry];
            var length = BitConverter.ToInt32(ico.Slice(entry + 8, 4));
            var offset = BitConverter.ToInt32(ico.Slice(entry + 12, 4));
            if (offset < 0 || length <= 0 || (long)offset + length > ico.Length)
            {
                continue;
            }

            var isPng = length >= 8 && ico.Slice(offset, 8).SequenceEqual(PngSignature);
            frames.Add(new IcoFrame(size, offset, length, isPng));
        }

        return frames;
    }

    /// <summary>
    /// <paramref name="pixelSize"/>（物理ピクセル）で表示するフレームを選ぶ。同じ大きさがあればそれ、
    /// 無ければそれより大きい中で最小のもの（縮めて使う）、それも無ければ最大のもの。
    /// 選べるのは PNG のフレームだけ（BMP の DIB は <c>BitmapImage</c> でそのまま読めないため）。無ければ null。
    /// </summary>
    public static IcoFrame? Select(IReadOnlyList<IcoFrame> frames, int pixelSize)
    {
        var png = frames.Where(f => f.IsPng).ToList();
        if (png.Count == 0)
        {
            return null;
        }

        return png.Where(f => f.Size >= pixelSize).OrderBy(f => f.Size).FirstOrDefault()
               ?? png.OrderByDescending(f => f.Size).First();
    }

    /// <summary>
    /// 論理ピクセルの大きさと表示倍率から、読み込む物理ピクセルの大きさを求める（端数は切り上げ。最小 1）。
    /// </summary>
    public static int PhysicalSize(double logicalSize, double scale) =>
        Math.Max(1, (int)Math.Ceiling((logicalSize * scale) - 0.001));

    private static ReadOnlySpan<byte> PngSignature => new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
}
