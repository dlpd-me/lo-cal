using Calendar.Core.Services;
using Xunit;

namespace Calendar.Core.Tests;

/// <summary>.ico から表示する大きさのフレームを選ぶ。</summary>
public class IcoFramesTests
{
    private static readonly byte[] Png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

    /// <summary>指定した大きさのフレームを持つ .ico を作る。<paramref name="bmp"/> の大きさは PNG でないデータにする。</summary>
    private static byte[] MakeIco(int[] sizes, params int[] bmp)
    {
        var header = 6 + (16 * sizes.Length);
        var data = new List<byte>();
        var ico = new List<byte> { 0, 0, 1, 0, (byte)sizes.Length, 0 };
        foreach (var size in sizes)
        {
            var body = bmp.Contains(size) ? new byte[] { 40, 0, 0, 0, 1, 2, 3, 4, (byte)size } : Png.Append((byte)size).ToArray();
            ico.Add((byte)(size >= 256 ? 0 : size));
            ico.Add((byte)(size >= 256 ? 0 : size));
            ico.AddRange(new byte[] { 0, 0, 1, 0, 32, 0 });
            ico.AddRange(BitConverter.GetBytes(body.Length));
            ico.AddRange(BitConverter.GetBytes(header + data.Count));
            data.AddRange(body);
        }

        ico.AddRange(data);
        return ico.ToArray();
    }

    [Fact]
    public void フレームの大きさと形式を読む()
    {
        var frames = IcoFrames.Read(MakeIco(new[] { 256, 32, 16 }, 16));

        Assert.Equal(new[] { 256, 32, 16 }, frames.Select(f => f.Size));
        Assert.Equal(new[] { true, true, false }, frames.Select(f => f.IsPng));
    }

    [Fact]
    public void アイコンでないデータは空()
    {
        Assert.Empty(IcoFrames.Read(new byte[] { 0x89, 0x50, 0x4E, 0x47 }));
        Assert.Empty(IcoFrames.Read(Array.Empty<byte>()));
    }

    [Theory]
    [InlineData(32, 32)] // 100%: 同じ大きさ
    [InlineData(64, 64)] // 200%
    [InlineData(48, 48)] // 150%
    [InlineData(40, 40)] // 125%
    [InlineData(56, 64)] // 175%: 無ければ大きい中で最小
    [InlineData(300, 256)] // 最大より大きければ最大
    public void 表示する物理ピクセルに合うフレームを選ぶ(int pixelSize, int expected)
    {
        var frames = IcoFrames.Read(MakeIco(new[] { 256, 128, 96, 64, 48, 40, 32, 24, 20, 16 }));

        Assert.Equal(expected, IcoFrames.Select(frames, pixelSize)!.Size);
    }

    [Fact]
    public void PNG_でないフレームは選ばない()
    {
        var frames = IcoFrames.Read(MakeIco(new[] { 256, 32 }, 32));

        Assert.Equal(256, IcoFrames.Select(frames, 32)!.Size);
        Assert.Null(IcoFrames.Select(IcoFrames.Read(MakeIco(new[] { 32 }, 32)), 32));
    }

    [Theory]
    [InlineData(32, 1.0, 32)]
    [InlineData(32, 1.25, 40)]
    [InlineData(32, 1.5, 48)]
    [InlineData(32, 1.75, 56)]
    [InlineData(32, 2.0, 64)]
    public void 論理ピクセルと表示倍率から物理ピクセルを求める(double logical, double scale, int expected)
    {
        Assert.Equal(expected, IcoFrames.PhysicalSize(logical, scale));
    }

    [Fact]
    public void 同梱のアイコンは全サイズが_PNG()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        foreach (var name in new[] { "calendar-icon-v4.ico", "calendar-icon-v4-mist.ico" })
        {
            var frames = IcoFrames.Read(File.ReadAllBytes(Path.Combine(root, "asset", name)));

            Assert.Contains(frames, f => f.Size == 32);
            Assert.Contains(frames, f => f.Size == 64);
            Assert.All(frames, f => Assert.True(f.IsPng, $"{name} {f.Size}px"));
        }
    }
}
