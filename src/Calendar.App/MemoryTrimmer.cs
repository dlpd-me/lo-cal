using System.Runtime;
using System.Runtime.InteropServices;

namespace Calendar.App;

/// <summary>
/// 一段落したところでメモリを OS へ返す。
///
/// 常駐時のメモリの大半は .NET と WinUI の土台で、予定データそのもの（2000 件で約 1.7MB）は小さい。
/// 目立つのは、ICS の読み込みや描画で一時的に確保したまま GC ヒープに残る領域と、起動時にしか
/// 使わないページが作業セットに居座る分。読み込みや画面の作り直しが落ち着いたら、
/// 圧縮 GC で空いたヒープを返し、作業セットを空にする（使うページは触れた時点で戻る）。
/// </summary>
internal static class MemoryTrimmer
{
    /// <summary>最後の要求からこの時間だけ静かなら実行する。連続する再描画のたびに走らせないため。</summary>
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(3);

    private static readonly Timer DebounceTimer = new(_ => TrimNow(), null, Timeout.Infinite, Timeout.Infinite);

    /// <summary>少し待ってからメモリを返す。何度呼んでも最後の 1 回だけ実行される。</summary>
    public static void Request() => DebounceTimer.Change(Quiet, Timeout.InfiniteTimeSpan);

    public static void TrimNow()
    {
        try
        {
            // Aggressive は空いたセグメントを OS へ返す（通常の GC はプロセス内に保持し続ける）。
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();

            using var process = System.Diagnostics.Process.GetCurrentProcess();
            SetProcessWorkingSetSize(process.Handle, -1, -1);
        }
        catch (Exception ex)
        {
            // 失敗しても動作には影響しない。
            System.Diagnostics.Debug.WriteLine(ex);
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessWorkingSetSize(IntPtr process, nint minimumSize, nint maximumSize);
}
