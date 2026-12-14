namespace Calendar.Core.Services;

/// <summary>
/// アプリの多重起動を防ぐ。
///
/// 名前付きミューテックスを最初に起動したプロセスが**終了まで所有し続け**、2 つ目以降の起動は
/// 所有できないことで既に起動中だと判断する。2 つ目の起動は名前付きイベントで起動中のプロセスへ
/// 「前面に出して」と伝えてから終了する（通知領域に常駐中でもメインウィンドウが開くように）。
///
/// ミューテックスはインスタンスのフィールドで保持する。ローカル変数のままだと GC で回収されて
/// 所有が外れ、多重起動を防げなくなる。
/// </summary>
public sealed class SingleInstanceGuard : IDisposable
{
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _activate;
    private readonly RegisteredWaitHandle _registration;
    private bool _disposed;

    private SingleInstanceGuard(Mutex mutex, EventWaitHandle activate)
    {
        _mutex = mutex;
        _activate = activate;
        _registration = ThreadPool.RegisterWaitForSingleObject(
            _activate, (_, _) => ActivationRequested?.Invoke(), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    /// <summary>2 つ目以降の起動から前面表示を求められた。スレッドプールで呼ばれる。</summary>
    public event Action? ActivationRequested;

    /// <summary>
    /// 単一起動の権利を得る。既に別のプロセスが起動中なら null。
    /// 名前はログオンセッション単位（<c>Local\</c>）。ユーザーごとに 1 つ起動できる。
    /// </summary>
    public static SingleInstanceGuard? TryAcquire(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var mutex = new Mutex(initiallyOwned: true, MutexName(name), out var createdNew);
        if (!createdNew)
        {
            mutex.Dispose();
            return null;
        }

        var activate = new EventWaitHandle(false, EventResetMode.AutoReset, EventName(name));
        return new SingleInstanceGuard(mutex, activate);
    }

    /// <summary>起動中のプロセスへ前面表示を求める。起動中のプロセスが無ければ false。</summary>
    public static bool SignalExisting(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        if (!EventWaitHandle.TryOpenExisting(EventName(name), out var activate))
        {
            return false;
        }

        using (activate)
        {
            return activate.Set();
        }
    }

    private static string MutexName(string name) => $@"Local\{name}.Instance";

    private static string EventName(string name) => $@"Local\{name}.Activate";

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _registration.Unregister(null);
        _activate.Dispose();
        try
        {
            _mutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // 所有したスレッドと別のスレッドから破棄された。ハンドルを閉じれば所有は外れる。
        }

        _mutex.Dispose();
    }
}
