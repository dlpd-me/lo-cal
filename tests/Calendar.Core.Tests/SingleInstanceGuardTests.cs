using Calendar.Core.Services;
using Xunit;

namespace Calendar.Core.Tests;

public class SingleInstanceGuardTests
{
    // テストごとに名前を変え、並列実行や実アプリと衝突しないようにする。
    private static string UniqueName() => $"Calendar.Tests.{Guid.NewGuid():n}";

    [Fact]
    public void 最初の起動だけが権利を得る()
    {
        var name = UniqueName();
        using var first = SingleInstanceGuard.TryAcquire(name);

        // 2 つ目の起動は別スレッド（＝別の所有者）から試みる。同じスレッドだと再帰取得になってしまう。
        var second = Task.Run(() => SingleInstanceGuard.TryAcquire(name)).Result;

        Assert.NotNull(first);
        Assert.Null(second);
    }

    [Fact]
    public void 解放すれば次の起動が権利を得る()
    {
        var name = UniqueName();
        var first = SingleInstanceGuard.TryAcquire(name);
        first!.Dispose();

        using var next = Task.Run(() => SingleInstanceGuard.TryAcquire(name)).Result;

        Assert.NotNull(next);
    }

    [Fact]
    public void 後からの起動の合図で前面表示が求められる()
    {
        var name = UniqueName();
        using var first = SingleInstanceGuard.TryAcquire(name)!;
        using var raised = new ManualResetEventSlim();
        first.ActivationRequested += raised.Set;

        var signaled = Task.Run(() => SingleInstanceGuard.SignalExisting(name)).Result;

        Assert.True(signaled);
        Assert.True(raised.Wait(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void 起動中のプロセスが無ければ合図は届かない()
    {
        Assert.False(SingleInstanceGuard.SignalExisting(UniqueName()));
    }
}
