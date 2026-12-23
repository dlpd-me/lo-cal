using Calendar.Core.Services;
using Microsoft.UI.Dispatching;
using Microsoft.Windows.AppLifecycle;
using Microsoft.Windows.AppNotifications;

namespace Calendar.App;

/// <summary>
/// 予定の通知を Windows の通知（トースト）として出す。
/// いつ何を鳴らすかは Core の <see cref="AlarmScheduler"/> が決め、ここはタイマーと表示、クリックの受け取りだけを担う。
/// </summary>
internal sealed class AlarmNotifier : IDisposable
{
    /// <summary>
    /// 確かめる間隔の上限。次の通知まで長くても、スリープ復帰や時計の変更に追従できるよう、この間隔で確かめる。
    /// </summary>
    private static readonly TimeSpan MaxInterval = TimeSpan.FromSeconds(30);

    private readonly CalendarService _service;
    private readonly DispatcherQueue _dispatcher;
    private readonly DispatcherQueueTimer _timer;
    private readonly Action<DateOnly?> _open;
    private AlarmScheduler? _scheduler;
    private bool _registered;
    private bool _disposed;

    /// <param name="service">予定と設定。</param>
    /// <param name="open">通知がクリックされたとき、その予定の日を渡して UI スレッドで呼ぶ。</param>
    public AlarmNotifier(CalendarService service, Action<DateOnly?> open)
    {
        _service = service;
        _open = open;
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        _timer = _dispatcher.CreateTimer();
        _timer.IsRepeating = false;
        _timer.Tick += (_, _) => Check();
    }

    /// <summary>
    /// 通知の送り手として Windows に登録し、クリックを受け取れるようにする。
    /// プロセスの AppUserModelID を付けたあとに呼ぶ（通知の送り手はこの ID で区別される）。
    /// </summary>
    public void Register(string displayName, string iconPath)
    {
        try
        {
            var manager = AppNotificationManager.Default;
            manager.NotificationInvoked += OnInvoked;
            manager.Register(displayName, new Uri(iconPath));
            _registered = true;

            // 終了していたアプリが、残っていた通知のクリックで起動されたとき。
            if (AppInstance.GetCurrent().GetActivatedEventArgs() is
                { Kind: ExtendedActivationKind.AppNotification, Data: AppNotificationActivatedEventArgs args })
            {
                OnInvoked(manager, args);
            }
        }
        catch (Exception e)
        {
            // 通知が使えない環境（管理者として実行した場合など）でも、カレンダーとしては使えるようにする。
            System.Diagnostics.Debug.WriteLine(e);
        }
    }

    /// <summary>
    /// 通知の時刻を見張り始める。予定を読み終えてから呼ぶ。先に始めると、止まっていた間に過ぎた通知を拾えない。
    /// </summary>
    public void Start()
    {
        if (_scheduler is not null || _disposed)
        {
            return;
        }

        _scheduler = new AlarmScheduler(_service);
        _service.Changed += OnChanged;
        Check();
    }

    private void OnChanged(object? sender, ChangeSet e) => _dispatcher.TryEnqueue(Check);

    private void Check()
    {
        if (_disposed || _scheduler is null)
        {
            return;
        }

        try
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            foreach (var notice in _scheduler.Check())
            {
                Show(notice, today);
            }
        }
        catch (Exception e)
        {
            // 1 回の失敗で見張りを止めない。
            System.Diagnostics.Debug.WriteLine(e);
        }

        var wait = _scheduler.Next is { } next ? next - DateTimeOffset.Now : MaxInterval;
        _timer.Interval = wait < TimeSpan.FromMilliseconds(100) ? TimeSpan.FromMilliseconds(100)
            : wait > MaxInterval ? MaxInterval : wait;
        _timer.Start();
    }

    private void Show(AlarmNotice notice, DateOnly today)
    {
        if (!_registered)
        {
            return;
        }

        try
        {
            AppNotificationManager.Default.Show(
                new AppNotification(AlarmToast.Xml(notice, today)) { Tag = AlarmToast.Tag(notice) });
        }
        catch (Exception e)
        {
            // 1 件を出せなくても、残りの通知は出す。
            System.Diagnostics.Debug.WriteLine(e);
        }
    }

    private void OnInvoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args)
    {
        var date = AlarmToast.ParseLaunch(args.Argument);
        _dispatcher.TryEnqueue(() => _open(date));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _timer.Stop();
        _service.Changed -= OnChanged;
        _scheduler?.Stop();
        if (_registered)
        {
            try
            {
                // このプロセスでの受け取りをやめる。以後のクリックは、アプリを起動して受け取る。
                AppNotificationManager.Default.Unregister();
            }
            catch (Exception e)
            {
                System.Diagnostics.Debug.WriteLine(e);
            }
        }
    }
}
