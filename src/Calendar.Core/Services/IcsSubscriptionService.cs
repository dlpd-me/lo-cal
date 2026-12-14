using System.Collections.Concurrent;
using Calendar.Core.Models;

namespace Calendar.Core.Services;

public sealed class SourceErrorEventArgs : EventArgs
{
    public required string SourceId { get; init; }

    public required string Message { get; init; }

    public Exception? Exception { get; init; }

    public DateTimeOffset OccurredAt { get; init; } = DateTimeOffset.Now;
}

public sealed class SourceLoadedEventArgs : EventArgs
{
    public required string SourceId { get; init; }

    public required ChangeSet Changes { get; init; }

    public DateTimeOffset LoadedAt { get; init; } = DateTimeOffset.Now;
}

/// <summary>購読ファイルの更新を検知したことを表す。取り込みは <see cref="CalendarService"/> が行う。</summary>
public sealed class ImportRequestedEventArgs : EventArgs
{
    public required CalendarSource Source { get; init; }
}

/// <summary>
/// 1 ファイルの更新を検知して処理を起動する監視器。
/// FileSystemWatcher の取りこぼしに備えて定期ポーリングを併用し、
/// 書き込み途中の連続イベントはデバウンスでまとめる。
/// </summary>
internal sealed class FileChangeWatcher : IDisposable
{
    private readonly string _path;
    private readonly Func<Task> _onChanged;
    private readonly Action<string, Exception?> _onError;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Timer _debounceTimer;
    private readonly Timer _pollTimer;
    private readonly TimeSpan _debounce;

    private FileSystemWatcher? _watcher;
    private DateTime _lastWriteUtc;
    private long _lastLength = -1;
    private bool _disposed;

    public FileChangeWatcher(
        string path,
        TimeSpan debounce,
        TimeSpan pollInterval,
        Func<Task> onChanged,
        Action<string, Exception?> onError)
    {
        _path = path;
        _debounce = debounce;
        _onChanged = onChanged;
        _onError = onError;
        _debounceTimer = new Timer(_ => _ = RunSafeAsync(), null, Timeout.Infinite, Timeout.Infinite);
        _pollTimer = new Timer(_ => _ = PollAsync(), null, pollInterval, pollInterval);

        StartWatching();
    }

    private void StartWatching()
    {
        var directory = Path.GetDirectoryName(_path);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
        {
            return;
        }

        try
        {
            _watcher = new FileSystemWatcher(directory)
            {
                // Atomic Replace（tmp 出力 → 置換）を捉えるため、名前変更と作成も監視する。
                Filter = Path.GetFileName(_path),
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName |
                               NotifyFilters.Size | NotifyFilters.CreationTime,
                IncludeSubdirectories = false,
            };
            _watcher.Changed += OnFileEvent;
            _watcher.Created += OnFileEvent;
            _watcher.Deleted += OnFileEvent;
            _watcher.Renamed += OnFileEvent;
            _watcher.Error += (_, e) =>
                _onError("ファイル監視でエラーが発生しました。ポーリングで継続します。", e.GetException());
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex)
        {
            _onError("ファイル監視を開始できませんでした。ポーリングで継続します。", ex);
        }
    }

    private void OnFileEvent(object sender, FileSystemEventArgs e) => Schedule();

    private void Schedule()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _debounceTimer.Change(_debounce, Timeout.InfiniteTimeSpan);
        }
        catch (ObjectDisposedException)
        {
            // 破棄済み。
        }
    }

    private async Task PollAsync()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            var info = new FileInfo(_path);
            var writeUtc = info.Exists ? info.LastWriteTimeUtc : DateTime.MinValue;
            var length = info.Exists ? info.Length : 0;
            if (writeUtc != _lastWriteUtc || length != _lastLength)
            {
                _lastWriteUtc = writeUtc;
                _lastLength = length;
                await RunSafeAsync().ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 次回のポーリングで再試行する。
        }
    }

    private async Task RunSafeAsync()
    {
        try
        {
            await RunAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _onError(ex.Message, ex);
        }
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _onChanged().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_watcher is not null)
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Dispose();
        }

        _debounceTimer.Dispose();
        _pollTimer.Dispose();
        _gate.Dispose();
    }
}

/// <summary>
/// 購読 ICS の監視とマスタ ICS の読み込みを担う（要求 2.1 / 2.2）。
///
/// - 購読 ICS（任意）: ファイルの更新を監視し、<see cref="ImportRequested"/> を発火する
/// - マスタ ICS: 監視しない。アプリしか書かないため、書いた側が
///   <see cref="ReloadAsync"/> を呼んでストアへ反映する
///
/// 解析に失敗した場合は直前のスナップショットを保持する（要求 6）。
/// </summary>
public sealed class IcsSubscriptionService : IDisposable
{
    private readonly CalendarStore _store;
    private readonly IcsSourceLoader _loader;
    private readonly ConcurrentDictionary<string, Subscription> _subscriptions = new(StringComparer.Ordinal);
    private bool _disposed;

    public IcsSubscriptionService(CalendarStore store, IcsSourceLoader? loader = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _loader = loader ?? new IcsSourceLoader();
    }

    /// <summary>変更通知をまとめる待ち時間。書き込み途中の連続イベントを吸収する。</summary>
    public TimeSpan DebounceInterval { get; set; } = TimeSpan.FromMilliseconds(700);

    /// <summary>変更通知を取りこぼした場合の保険となるポーリング間隔。</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(30);

    public event EventHandler<SourceErrorEventArgs>? Error;

    public event EventHandler<SourceLoadedEventArgs>? Loaded;

    /// <summary>購読ファイルの更新を検知したときに発火する。</summary>
    public event EventHandler<ImportRequestedEventArgs>? ImportRequested;

    public IReadOnlyCollection<string> SubscribedSourceIds => _subscriptions.Keys.ToArray();

    /// <summary>カレンダーの監視を開始し、マスタの初回読み込みを行う。</summary>
    public async Task SubscribeAsync(CalendarSource source, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);

        Unsubscribe(source.Id);

        var subscription = new Subscription(source, this);
        _subscriptions[source.Id] = subscription;

        await ReloadAsync(source.Id, cancellationToken).ConfigureAwait(false);
    }

    public void Unsubscribe(string sourceId)
    {
        if (_subscriptions.TryRemove(sourceId, out var subscription))
        {
            subscription.Dispose();
        }
    }

    /// <summary>マスタを読み直す（要求 2.2 の手動リロード）。</summary>
    public async Task ReloadAsync(string sourceId, CancellationToken cancellationToken = default)
    {
        if (_subscriptions.TryGetValue(sourceId, out var subscription))
        {
            await subscription.ReloadMasterAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task ReloadAllAsync(CancellationToken cancellationToken = default)
    {
        foreach (var subscription in _subscriptions.Values.ToArray())
        {
            await subscription.ReloadMasterAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>購読ファイルからの取り込みを手動で要求する。</summary>
    public void RequestImport(string sourceId)
    {
        if (_subscriptions.TryGetValue(sourceId, out var subscription))
        {
            subscription.RaiseImportRequested();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var s in _subscriptions.Values.ToArray())
        {
            s.Dispose();
        }

        _subscriptions.Clear();
    }

    private void RaiseError(string sourceId, string message, Exception? exception) =>
        Error?.Invoke(this, new SourceErrorEventArgs { SourceId = sourceId, Message = message, Exception = exception });

    private void RaiseLoaded(string sourceId, ChangeSet changes) =>
        Loaded?.Invoke(this, new SourceLoadedEventArgs { SourceId = sourceId, Changes = changes });

    private sealed class Subscription : IDisposable
    {
        private readonly CalendarSource _source;
        private readonly IcsSubscriptionService _owner;

        /// <summary>マスタ読み込みの直列化。マスタはアプリしか書かないため監視は持たない。</summary>
        private readonly SemaphoreSlim _masterGate = new(1, 1);

        private readonly FileChangeWatcher? _importWatcher;

        private ulong? _lastHash;
        private bool _disposed;

        public Subscription(CalendarSource source, IcsSubscriptionService owner)
        {
            _source = source;
            _owner = owner;

            if (source.HasSubscription)
            {
                _importWatcher = new FileChangeWatcher(
                    source.WatchPath!, owner.DebounceInterval, owner.PollInterval,
                    () =>
                    {
                        RaiseImportRequested();
                        return Task.CompletedTask;
                    },
                    (message, ex) => owner.RaiseError(source.Id, $"{source.Name}: {message}", ex));
            }
        }

        public void RaiseImportRequested() =>
            _owner.ImportRequested?.Invoke(_owner, new ImportRequestedEventArgs { Source = _source });

        public async Task ReloadMasterAsync(CancellationToken cancellationToken)
        {
            await _masterGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await LoadMasterAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _masterGate.Release();
            }
        }

        private async Task LoadMasterAsync(CancellationToken cancellationToken)
        {
            try
            {
                var snapshot = await _owner._loader
                    .LoadAsync(_source.Id, _source.Path, _lastHash, cancellationToken)
                    .ConfigureAwait(false);
                if (snapshot is null)
                {
                    // 内容に変化なし。再解析も再描画も行わない。
                    return;
                }

                _lastHash = snapshot.ContentHash;
                foreach (var (tzId, offset) in _owner._loader.TimeZoneFallbacks)
                {
                    _owner._store.TimeZones.RegisterFallbackOffset(tzId, offset);
                }

                var changes = _owner._store.Update(snapshot);
                _owner.RaiseLoaded(_source.Id, changes);
            }
            catch (Exception ex)
            {
                // 解析失敗時は直前のスナップショットを保持したままエラーだけ通知する（要求 6）。
                _owner.RaiseError(_source.Id, $"{_source.Name}: {ex.Message}", ex);
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _importWatcher?.Dispose();
            _masterGate.Dispose();
        }
    }
}
