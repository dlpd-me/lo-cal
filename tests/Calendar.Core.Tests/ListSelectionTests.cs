using Calendar.Core.Services;
using Xunit;

namespace Calendar.Core.Tests;

/// <summary>選択欄から書き戻された位置の扱い。</summary>
public class ListSelectionTests
{
    [Fact]
    public void 選択なしが書き戻されても今の位置を保つ() => Assert.Equal(2, ListSelection.Accept(2, -1));

    [Theory]
    [InlineData(2, 0)]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    public void 選んだ位置はそのまま受け取る(int current, int written) =>
        Assert.Equal(written, ListSelection.Accept(current, written));
}
