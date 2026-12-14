using System.Runtime.InteropServices;
using Calendar.Core.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace Calendar.App;

/// <summary>
/// エントリポイント。XAML が生成する Main の代わりに置き（<c>DISABLE_XAML_GENERATED_MAIN</c>）、
/// XAML の起動前に多重起動を判定する。
///
/// 2 つ目の起動はウィンドウも通知領域のアイコンも作らず、起動中のプロセスへメインウィンドウを
/// 前面に出すよう伝えて終了する。<see cref="App.OnLaunched"/> で判定すると、その時点で XAML の
/// 初期化が済んでおり、判定より先に処理が走る余地も残るため、ここで行う。
/// </summary>
public static class Program
{
    /// <summary>単一起動の名前。インストーラーの AppId と揃える。</summary>
    private const string InstanceName = "Calendar-B7C1F2A4-6D51-4F0B-9E2C-3A5D8E7F1C90";

    /// <summary>アプリの生存中に保持する。破棄するとミューテックスの所有が外れる。</summary>
    internal static SingleInstanceGuard? Guard { get; private set; }

    [STAThread]
    private static void Main(string[] args)
    {
        Guard = SingleInstanceGuard.TryAcquire(InstanceName);
        if (Guard is null)
        {
            // 起動中のプロセスが前面に出られるよう、前面化の権利を渡してから合図する
            // （ユーザーが起動したこのプロセスは前面化の権利を持っている）。
            AllowSetForegroundWindow(-1 /* ASFW_ANY */);
            SingleInstanceGuard.SignalExisting(InstanceName);
            return;
        }

        // タスクバーの ID は、選ばれているアイコンで決まるため、設定を読んだあと（App.OnLaunched）で付ける。
        try
        {
            WinRT.ComWrappersSupport.InitializeComWrappers();
            Application.Start(_ =>
            {
                var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
                SynchronizationContext.SetSynchronizationContext(context);
                new App();
            });
        }
        finally
        {
            Guard.Dispose();
        }
    }

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);
}
