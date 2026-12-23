using System.Collections.Concurrent;
using Calendar.Core.Ics;
using Calendar.Core.Models;

namespace Calendar.Core.Services;

/// <summary>
/// UI から使うファサード。設定・監視・ストアをまとめ、カレンダー操作を 1 か所に集約する。
///
/// 予定の正本（マスタ）は常にアプリが管理する ICS ファイル。
/// 購読ファイルを指定した場合は、その更新を検知してマスタへ取り込む
/// （増分更新＝UID キーで追加・更新のみ / 同期＝全置換 / 期間内同期＝購読ファイルの期間内だけ全置換）。
/// </summary>
public sealed class CalendarService : IDisposable
{
    private readonly SettingsStore _settingsStore;
    private readonly List<CalendarSource> _sources = new();
    private readonly object _sync = new();

    /// <summary>
    /// マスタ更新の直列化。購読ファイル検知による自動取り込みと、
    /// UI 操作による更新が同時に走ると同じファイルを読み書きしてしまう。
    /// </summary>
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _masterLocks = new(StringComparer.Ordinal);

    private AppSettings _settings;
    private bool _disposed;

    public CalendarService(SettingsStore? settingsStore = null, CalendarStore? store = null)
    {
        _settingsStore = settingsStore ?? new SettingsStore();
        _settings = new AppSettings();
        Store = store ?? new CalendarStore();
        Subscriptions = new IcsSubscriptionService(Store);
        Subscriptions.Error += (_, e) => Error?.Invoke(this, e);
        Subscriptions.Loaded += (_, e) => Loaded?.Invoke(this, e);
        Subscriptions.ImportRequested += OnImportRequested;
        Store.Changed += (_, e) => Changed?.Invoke(this, e);
    }

    public CalendarStore Store { get; }

    public IcsSubscriptionService Subscriptions { get; }

    public event EventHandler<ChangeSet>? Changed;

    public event EventHandler<SourceErrorEventArgs>? Error;

    public event EventHandler<SourceLoadedEventArgs>? Loaded;

    public IReadOnlyList<CalendarSource> Sources
    {
        get
        {
            lock (_sync)
            {
                return _sources.ToArray();
            }
        }
    }

    public AppTheme Theme
    {
        get => _settings.Theme;
        set
        {
            _settings.Theme = value;
            SaveSettings();
        }
    }

    public WindowPlacement? WindowPlacement
    {
        get => _settings.Window;
        set
        {
            _settings.Window = value;
            SaveSettings();
        }
    }

    /// <summary>右ペインの幅。ウィンドウサイズと同様に次回起動時へ引き継ぐ。</summary>
    public double SidePaneWidth
    {
        get => _settings.SidePaneWidth;
        set
        {
            if (Math.Abs(_settings.SidePaneWidth - value) < 0.5)
            {
                return;
            }

            _settings.SidePaneWidth = value;
            SaveSettings();
        }
    }

    /// <summary>選択中のカラーテーマ。未知の ID が保存されていても既定へ落ちる。</summary>
    public ColorPreset ColorPreset => ColorPresets.Resolve(_settings.ColorPresetId);

    public string ColorPresetId
    {
        get => ColorPreset.Id;
        set
        {
            var id = ColorPresets.Resolve(value).Id;
            if (string.Equals(ColorPresetId, id, StringComparison.Ordinal))
            {
                return;
            }

            _settings.ColorPresetId = id;
            SaveSettings();
        }
    }

    /// <summary>右ペインを表示するか。上部のボタンで切り替え、次回起動時へ引き継ぐ。</summary>
    public bool ShowSidePane
    {
        get => _settings.ShowSidePane;
        set
        {
            if (_settings.ShowSidePane == value)
            {
                return;
            }

            _settings.ShowSidePane = value;
            SaveSettings();
        }
    }

    /// <summary>下部のステータスバーを表示するか。</summary>
    public bool ShowStatusBar
    {
        get => _settings.ShowStatusBar;
        set
        {
            if (_settings.ShowStatusBar == value)
            {
                return;
            }

            _settings.ShowStatusBar = value;
            SaveSettings();
        }
    }

    /// <summary>独自のタイトルバーを使うか。false なら OS 標準のタイトルバーに戻す。</summary>
    public bool UseCustomTitleBar
    {
        get => _settings.UseCustomTitleBar;
        set
        {
            if (_settings.UseCustomTitleBar == value)
            {
                return;
            }

            _settings.UseCustomTitleBar = value;
            SaveSettings();
        }
    }

    /// <summary>ウィンドウのアイコン。未知の ID は既定として扱う。</summary>
    public AppIconOption AppIcon => AppIcons.Resolve(_settings.AppIconId);

    public string AppIconId
    {
        get => AppIcon.Id;
        set
        {
            var id = AppIcons.Resolve(value).Id;
            if (string.Equals(AppIconId, id, StringComparison.Ordinal))
            {
                return;
            }

            _settings.AppIconId = id;
            SaveSettings();
        }
    }

    /// <summary>通知領域に常駐するか。</summary>
    public bool ResideInTray
    {
        get => _settings.ResideInTray;
        set
        {
            if (_settings.ResideInTray == value)
            {
                return;
            }

            _settings.ResideInTray = value;
            SaveSettings();
        }
    }

    /// <summary>画面全体（UI）のフォント。空文字はシステム既定。</summary>
    public string UiFontFamily
    {
        get => FontOptions.Normalize(_settings.UiFontFamily);
        set
        {
            var normalized = FontOptions.Normalize(value);
            if (string.Equals(UiFontFamily, normalized, StringComparison.Ordinal))
            {
                return;
            }

            _settings.UiFontFamily = normalized;
            SaveSettings();
        }
    }

    /// <summary>予定の表示に使うフォント。UI とは別に選べる。</summary>
    public string EventFontFamily
    {
        get => FontOptions.Normalize(_settings.EventFontFamily);
        set
        {
            var normalized = FontOptions.Normalize(value);
            if (string.Equals(EventFontFamily, normalized, StringComparison.Ordinal))
            {
                return;
            }

            _settings.EventFontFamily = normalized;
            SaveSettings();
        }
    }

    /// <summary>予定の通知を出すか。</summary>
    public bool NotificationsEnabled
    {
        get => _settings.NotificationsEnabled;
        set
        {
            if (_settings.NotificationsEnabled == value)
            {
                return;
            }

            _settings.NotificationsEnabled = value;

            // オフの間に過ぎた通知を、オンに戻した後の起動で鳴らさない。
            _settings.LastAlarmCheckUtc = DateTime.UtcNow;
            SaveSettings();
            Changed?.Invoke(this, new ChangeSet { SourceId = string.Empty });
        }
    }

    /// <summary>既定の通知。新規の予定の初期値と、取り込んだ予定への適用（カレンダーごとの設定）に使う。</summary>
    public AlarmDefaults AlarmDefaults
    {
        get => new(
            _settings.DefaultTimedAlarmMinutes.Distinct().Take(AlarmPlanner.MaxTimed).Select(EventAlarm.Before).ToArray(),
            _settings.DefaultAllDayAlarmMinutes is { } m
                ? new[] { new EventAlarm(TimeSpan.FromMinutes(m)) }
                : Array.Empty<EventAlarm>());
        set
        {
            _settings.DefaultTimedAlarmMinutes = value.Timed
                .Select(a => (int)-a.Offset.TotalMinutes).Distinct().Take(AlarmPlanner.MaxTimed).ToList();
            _settings.DefaultAllDayAlarmMinutes = value.AllDay.Count > 0 ? (int)value.AllDay[0].Offset.TotalMinutes : null;
            SaveSettings();
            Changed?.Invoke(this, new ChangeSet { SourceId = string.Empty });
        }
    }

    /// <summary>通知を最後に確かめた時刻。</summary>
    public DateTimeOffset? LastAlarmCheck
    {
        get => _settings.LastAlarmCheckUtc is { } t ? new DateTimeOffset(DateTime.SpecifyKind(t, DateTimeKind.Utc)) : null;
        set
        {
            _settings.LastAlarmCheckUtc = value?.UtcDateTime;
            SaveSettings();
        }
    }

    /// <summary>この通知をもう出したか。</summary>
    public bool IsAlarmDelivered(AlarmNotice notice)
    {
        var key = notice.Key;
        return _settings.DeliveredAlarms.Any(d => d.Key == key);
    }

    /// <summary>出した通知と確かめた時刻を記録する。<paramref name="keepAfter"/> より前の記録は捨てる。</summary>
    public void RecordDeliveredAlarms(IEnumerable<AlarmNotice> notices, DateTimeOffset checkedAt, DateTimeOffset keepAfter)
    {
        _settings.DeliveredAlarms.RemoveAll(d => d.FireAtUtc < keepAfter.UtcDateTime);
        _settings.DeliveredAlarms.AddRange(
            notices.Select(n => new DeliveredAlarm { Key = n.Key, FireAtUtc = n.FireAt.UtcDateTime }));
        LastAlarmCheck = checkedAt;
    }

    /// <summary>取り込んだ予定の通知の扱いを、カレンダーごとに変える。</summary>
    public void SetAlarmOptions(string sourceId, bool ringImported, bool applyDefault)
    {
        var source = FindSource(sourceId);
        if (source is null || (source.RingImportedAlarms == ringImported && source.ApplyDefaultAlarms == applyDefault))
        {
            return;
        }

        source.RingImportedAlarms = ringImported;
        source.ApplyDefaultAlarms = applyDefault;
        SaveSettings();
        Changed?.Invoke(this, new ChangeSet { SourceId = sourceId });
    }

    /// <summary>
    /// 予定に実際に効く通知（<see cref="AlarmPlanner.Effective"/>）。
    /// 全体のオン・オフ（<see cref="NotificationsEnabled"/>）は見ない。
    /// </summary>
    public IReadOnlyList<EventAlarm> EffectiveAlarms(CalendarEvent e) =>
        FindSource(e.SourceId) is { } source
            ? AlarmPlanner.Effective(e, source, AlarmDefaults)
            : Array.Empty<EventAlarm>();

    public IReadOnlyList<KeywordColorRule> KeywordColors => _settings.KeywordColors;

    public IReadOnlyList<CategoryColorRule> CategoryColors => _settings.CategoryColors;

    /// <summary>キーワード・カテゴリの色分け規則を差し替える。</summary>
    public void SetColorRules(
        IEnumerable<KeywordColorRule> keywordRules, IEnumerable<CategoryColorRule> categoryRules)
    {
        _settings.KeywordColors = keywordRules
            .Where(r => !string.IsNullOrWhiteSpace(r.Keyword))
            .ToList();
        _settings.CategoryColors = categoryRules
            .Where(r => !string.IsNullOrWhiteSpace(r.Category))
            .ToList();
        SaveSettings();
        Changed?.Invoke(this, new ChangeSet { SourceId = string.Empty });
    }

    /// <summary>現在の設定にもとづく色の解決器を作る。</summary>
    public EventColorResolver CreateColorResolver() =>
        new(_settings.KeywordColors, _settings.CategoryColors);

    /// <summary>
    /// 設定だけを同期的に読み込む。ICS の読み込み・解析を伴わないため、
    /// ウィンドウを表示する前にテーマやウィンドウ位置を確定させる用途に使う。
    /// </summary>
    public void LoadSettings()
    {
        _settings = _settingsStore.Load();
        Subscriptions.PollInterval = TimeSpan.FromSeconds(Math.Max(5, _settings.PollIntervalSeconds));

        Directory.CreateDirectory(_settingsStore.CalendarsDirectory);

        lock (_sync)
        {
            _sources.Clear();
            foreach (var setting in _settings.Sources)
            {
                _sources.Add(MigrateIfNeeded(setting.ToSource()));
            }
        }
    }

    /// <summary>
    /// 旧形式（購読ファイル自体をマスタとして扱っていた）の設定を新形式へ移行する。
    /// マスタはアプリ管理のディレクトリに置き、旧パスは購読元として引き継ぐ。
    /// </summary>
    private CalendarSource MigrateIfNeeded(CalendarSource source)
    {
        if (IsManagedMasterPath(source.Path))
        {
            return source;
        }

        source.WatchPath ??= source.Path;
        source.Path = MasterPathFor(source.Id);
        return source;
    }

    private bool IsManagedMasterPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        return string.Equals(
            directory?.TrimEnd(Path.DirectorySeparatorChar),
            Path.GetFullPath(_settingsStore.CalendarsDirectory).TrimEnd(Path.DirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase);
    }

    private string MasterPathFor(string id) => Path.Combine(_settingsStore.CalendarsDirectory, id + ".ics");

    /// <summary>登録済みカレンダーの監視を開始する（要求 2.1 の再起動後自動読み込み）。</summary>
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        foreach (var source in Sources)
        {
            EnsureMasterFile(source);
            await Subscriptions.SubscribeAsync(source, cancellationToken).ConfigureAwait(false);

            // 起動時にも購読ファイルを取り込み、停止中の更新を反映する。
            if (source.HasSubscription)
            {
                await ImportFromSubscriptionAsync(source, force: false, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>設定を読み込み、監視を開始する。</summary>
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        LoadSettings();
        await StartAsync(cancellationToken).ConfigureAwait(false);
    }

    public CalendarSource? FindSource(string sourceId)
    {
        lock (_sync)
        {
            return _sources.FirstOrDefault(s => s.Id == sourceId);
        }
    }

    /// <summary>カレンダーを追加する。<paramref name="watchPath"/> を指定すると購読も設定する。</summary>
    public async Task<CalendarSource> AddCalendarAsync(
        string name,
        string? watchPath = null,
        CalendarUpdateMode updateMode = CalendarUpdateMode.Incremental,
        bool isHolidayCalendar = false,
        CancellationToken cancellationToken = default)
    {
        var id = CalendarSource.NewId();
        var source = new CalendarSource
        {
            Id = id,
            Name = string.IsNullOrWhiteSpace(name) ? "カレンダー" : name.Trim(),
            Path = MasterPathFor(id),
            WatchPath = string.IsNullOrWhiteSpace(watchPath) ? null : watchPath,
            UpdateMode = updateMode,
            IsHolidayCalendar = isHolidayCalendar,
        };

        lock (_sync)
        {
            // 新規カレンダーの色は、選択中のカラーテーマのパレットから順に割り当てる。
            var palette = ColorPreset.Palette;
            source.ColorHex = palette[_sources.Count % palette.Count].Hex;
            _sources.Add(source);
        }

        EnsureMasterFile(source);
        SaveSettings();
        await Subscriptions.SubscribeAsync(source, cancellationToken).ConfigureAwait(false);

        if (source.HasSubscription)
        {
            await ImportFromSubscriptionAsync(source, force: false, cancellationToken).ConfigureAwait(false);
        }

        return source;
    }

    /// <summary>購読設定（監視対象ファイルと更新方式）を変更する。</summary>
    public async Task SetSubscriptionAsync(
        string sourceId,
        string? watchPath,
        CalendarUpdateMode updateMode,
        CancellationToken cancellationToken = default)
    {
        var source = RequireSource(sourceId);
        source.WatchPath = string.IsNullOrWhiteSpace(watchPath) ? null : watchPath;
        source.UpdateMode = updateMode;
        SaveSettings();

        await Subscriptions.SubscribeAsync(source, cancellationToken).ConfigureAwait(false);
        if (source.HasSubscription)
        {
            // 購読先や更新方式を変えたときは、内容が同じでも取り込み直す。
            await ImportFromSubscriptionAsync(source, force: true, cancellationToken).ConfigureAwait(false);
        }
    }

    public void RemoveSource(string sourceId)
    {
        CalendarSource? source;
        lock (_sync)
        {
            source = _sources.FirstOrDefault(s => s.Id == sourceId);
            if (source is not null)
            {
                _sources.Remove(source);
            }
        }

        if (source is null)
        {
            return;
        }

        Subscriptions.Unsubscribe(sourceId);
        Store.Remove(sourceId);

        // マスタはアプリ管理のファイルなので一緒に削除する。購読元のファイルは触らない。
        if (File.Exists(source.Path))
        {
            try
            {
                File.Delete(source.Path);
            }
            catch (IOException)
            {
                // 削除できなくても設定からは外れている。
            }
        }

        SaveSettings();
    }

    public void SetVisibility(string sourceId, bool visible)
    {
        var source = FindSource(sourceId);
        if (source is null || source.IsVisible == visible)
        {
            return;
        }

        source.IsVisible = visible;
        SaveSettings();
        Changed?.Invoke(this, new ChangeSet { SourceId = sourceId });
    }

    public void RenameSource(string sourceId, string name)
    {
        var source = FindSource(sourceId);
        if (source is null)
        {
            return;
        }

        source.Name = name;
        SaveSettings();
    }

    public void SetColor(string sourceId, string colorHex)
    {
        var source = FindSource(sourceId);
        if (source is null || string.Equals(source.ColorHex, colorHex, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        source.ColorHex = colorHex;
        SaveSettings();
        Changed?.Invoke(this, new ChangeSet { SourceId = sourceId });
    }

    /// <summary>表示中カレンダーのオカレンスを取得する。</summary>
    public IReadOnlyList<EventOccurrence> GetOccurrences(DateTimeOffset from, DateTimeOffset to)
    {
        var visible = Sources.Where(s => s.IsVisible).Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        return Store.GetOccurrences(from, to, visible.Contains);
    }

    /// <summary>祝日カレンダーに登録された日付か（月表示の色分け用）。</summary>
    public string? GetHolidayName(DateOnly date)
    {
        var holidaySources = Sources.Where(s => s.IsHolidayCalendar && s.IsVisible)
            .Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        if (holidaySources.Count == 0)
        {
            return null;
        }

        var localMidnight = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue),
            Store.TimeZones.LocalTimeZone.GetUtcOffset(date.ToDateTime(TimeOnly.MinValue)));
        var occurrences = Store.GetOccurrences(localMidnight, localMidnight.AddDays(1), holidaySources.Contains);
        return occurrences.FirstOrDefault(o => o.IsAllDay || o.Start.Date == date.ToDateTime(TimeOnly.MinValue).Date)?
            .Summary;
    }

    /// <summary>カレンダーの全予定（繰り返しは親の予定 1 件）を開始順に読み出す。画面では使わず、テストで取り込みの結果を確かめるのに使う。</summary>
    public IReadOnlyList<CalendarEvent> GetEvents(string sourceId)
    {
        var snapshot = Store.GetSnapshot(sourceId);
        if (snapshot is null)
        {
            return Array.Empty<CalendarEvent>();
        }

        return snapshot.Groups.Values
            .Select(g => g.Master)
            .OrderBy(e => e.Start.Value)
            .ToArray();
    }

    /// <summary>マスタへ予定を追加・更新する（UID 一致なら上書き）。</summary>
    public Task UpsertEventAsync(string sourceId, CalendarEvent newEvent,
        CancellationToken cancellationToken = default) =>
        UpsertEventsAsync(sourceId, new[] { newEvent }, cancellationToken);

    public async Task UpsertEventsAsync(
        string sourceId, IEnumerable<CalendarEvent> newEvents, CancellationToken cancellationToken = default)
    {
        var source = RequireSource(sourceId);
        await WithMasterLockAsync(sourceId, async () =>
        {
            var merged = MergeByUid(ReadMasterEvents(source), newEvents, sourceId);
            _ = await WriteMasterFileAsync(source.Path, merged, source.Name, cancellationToken)
                .ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);

        // 再読み込みは内容ハッシュで判定されるため、常に呼んでも解析は走らない。
        await Subscriptions.ReloadAsync(sourceId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 画面で追加・修正した予定を保存する。修正ではカレンダーを移せない
    /// （例外回を持つ予定の一式を移す必要があり、移動先の UID 衝突も起きうるため）。
    /// </summary>
    public async Task<CalendarEvent> SaveEventAsync(EventDraft draft, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (draft.Original is { } original && original.SourceId != draft.SourceId)
        {
            throw new InvalidOperationException("予定の修正ではカレンダーを変更できません。");
        }

        var saved = draft.ToEvent(Store.TimeZones);
        await UpsertEventAsync(draft.SourceId, saved, cancellationToken).ConfigureAwait(false);
        return saved;
    }

    /// <summary>マスタから予定を削除する。増分更新では削除が自動では起きないため手動で行う。</summary>
    public async Task DeleteEventAsync(string sourceId, string uid, CancellationToken cancellationToken = default)
    {
        var source = RequireSource(sourceId);
        await WithMasterLockAsync(sourceId, async () =>
        {
            var remaining = ReadMasterEvents(source).Where(e => e.Uid != uid).ToList();
            _ = await WriteMasterFileAsync(source.Path, remaining, source.Name, cancellationToken)
                .ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);

        await Subscriptions.ReloadAsync(sourceId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>ICS ファイルをマスタへ取り込む。UID 一致は上書き更新。</summary>
    public async Task<int> ImportIcsAsync(
        string sourceId, string icsPath, CancellationToken cancellationToken = default)
    {
        var source = RequireSource(sourceId);
        var text = await IcsSourceLoader.ReadAllTextWithRetryAsync(icsPath, cancellationToken).ConfigureAwait(false);
        var document = IcsParser.Parse(text, sourceId);

        await WithMasterLockAsync(sourceId, async () =>
        {
            var merged = MergeByUid(ReadMasterEvents(source), document.Events, sourceId);
            _ = await WriteMasterFileAsync(source.Path, merged, source.Name, cancellationToken)
                .ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);

        await Subscriptions.ReloadAsync(sourceId, cancellationToken).ConfigureAwait(false);
        return document.Events.Count;
    }

    /// <summary>
    /// 購読ファイルをマスタへ反映する。
    /// 増分更新は UID キーの追加・更新のみ（削除しない）、同期は全置換、期間内同期は期間内だけ全置換。
    /// </summary>
    public async Task<int> ImportFromSubscriptionAsync(
        CalendarSource source, bool force = false, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!source.HasSubscription || !File.Exists(source.WatchPath))
        {
            return 0;
        }

        try
        {
            // 一次判定: 更新日時とサイズが取り込み時と同じなら、ファイルを読まずに終える。
            // ハッシュは全体を読まないと出せないため、大きな購読ファイルほどこの判定が効く。
            var info = new FileInfo(source.WatchPath!);
            if (!force &&
                info.LastWriteTimeUtc == source.LastImportWriteUtc &&
                info.Length == source.LastImportLength)
            {
                return 0;
            }

            var text = await IcsSourceLoader.ReadAllTextWithRetryAsync(source.WatchPath!, cancellationToken)
                .ConfigureAwait(false);

            // 二次判定: 内容が取り込み済みと同じなら解析しない。起動のたびの無駄な処理を避けるとともに、
            // 増分更新で手動削除した予定が再起動のたびに復活するのを防ぐ。
            var hash = Fnv1a.Compute(text);
            if (!force && hash == source.LastImportHash)
            {
                // 日時だけが変わっていた場合は、次回に一次判定で済むよう記録し直す。
                RememberImport(source, info, hash);
                return 0;
            }

            var document = IcsParser.Parse(text, source.Id);

            await WithMasterLockAsync(source.Id, async () =>
            {
                var events = source.UpdateMode switch
                {
                    CalendarUpdateMode.Sync => document.Events.Select(e => e.WithSourceId(source.Id)).ToList(),
                    CalendarUpdateMode.PeriodSync =>
                        SyncWithinPeriod(ReadMasterEvents(source), document.Events, source.Id, Store.TimeZones),
                    _ => MergeByUid(ReadMasterEvents(source), document.Events, source.Id),
                };

                _ = await WriteMasterFileAsync(source.Path, events, source.Name, cancellationToken)
                    .ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);

            RememberImport(source, info, hash);

            await Subscriptions.ReloadAsync(source.Id, cancellationToken).ConfigureAwait(false);
            return document.Events.Count;
        }
        catch (Exception ex) when (ex is IcsParseException or IOException or UnauthorizedAccessException)
        {
            // 取り込みに失敗してもマスタは壊さない（要求 6）。
            Error?.Invoke(this, new SourceErrorEventArgs
            {
                SourceId = source.Id,
                Message = $"{source.Name}: 購読ファイルを取り込めませんでした（{ex.Message}）",
                Exception = ex,
            });
            return 0;
        }
    }

    /// <summary>
    /// 購読ファイルからの取り込みを手動で実行する。
    /// 手動実行なので、内容が取り込み済みでも既定で読み直す。
    /// </summary>
    public Task<int> ImportFromSubscriptionAsync(
        string sourceId, bool force = true, CancellationToken cancellationToken = default)
    {
        var source = FindSource(sourceId);
        return source is null
            ? Task.FromResult(0)
            : ImportFromSubscriptionAsync(source, force, cancellationToken);
    }

    /// <summary>祝日 CSV を取り込む。</summary>
    public async Task<int> ImportHolidayCsvAsync(
        string sourceId, string csvPath, CancellationToken cancellationToken = default)
    {
        var source = RequireSource(sourceId);
        var imported = HolidayCsvImporter.ImportFile(csvPath, sourceId);

        await WithMasterLockAsync(sourceId, async () =>
        {
            var merged = MergeByUid(ReadMasterEvents(source), imported, sourceId);
            _ = await WriteMasterFileAsync(source.Path, merged, source.Name, cancellationToken)
                .ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);

        source.IsHolidayCalendar = true;
        SaveSettings();
        await Subscriptions.ReloadAsync(sourceId, cancellationToken).ConfigureAwait(false);
        return imported.Count;
    }

    public Task ReloadAllAsync(CancellationToken cancellationToken = default) =>
        Subscriptions.ReloadAllAsync(cancellationToken);

    private async void OnImportRequested(object? sender, ImportRequestedEventArgs e)
    {
        try
        {
            await ImportFromSubscriptionAsync(e.Source).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Error?.Invoke(this, new SourceErrorEventArgs
            {
                SourceId = e.Source.Id,
                Message = $"{e.Source.Name}: 購読ファイルの取り込みに失敗しました。",
                Exception = ex,
            });
        }
    }

    /// <summary>取り込み済みの目印（更新日時・サイズ・内容ハッシュ）を記録する。</summary>
    private void RememberImport(CalendarSource source, FileInfo info, ulong hash)
    {
        source.LastImportHash = hash;
        source.LastImportWriteUtc = info.LastWriteTimeUtc;
        source.LastImportLength = info.Length;
        SaveSettings();
    }

    private CalendarSource RequireSource(string sourceId) =>
        FindSource(sourceId) ?? throw new InvalidOperationException($"カレンダーが見つかりません: {sourceId}");

    private async Task WithMasterLockAsync(
        string sourceId, Func<Task> action, CancellationToken cancellationToken)
    {
        var gate = _masterLocks.GetOrAdd(sourceId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await action().ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    private void EnsureMasterFile(CalendarSource source)
    {
        Directory.CreateDirectory(_settingsStore.CalendarsDirectory);
        if (!File.Exists(source.Path))
        {
            _ = WriteMasterFileAsync(source.Path, Array.Empty<CalendarEvent>(), source.Name, CancellationToken.None)
                .GetAwaiter().GetResult();
        }
    }

    private static List<CalendarEvent> ReadMasterEvents(CalendarSource source)
    {
        if (!File.Exists(source.Path))
        {
            return new List<CalendarEvent>();
        }

        try
        {
            // 監視側が同じファイルを開いていても読めるよう共有指定で開く。
            using var stream = new FileStream(
                source.Path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, System.Text.Encoding.UTF8, true);
            return IcsParser.Parse(reader.ReadToEnd(), source.Id).Events.ToList();
        }
        catch (Exception ex) when (ex is IcsParseException or IOException or UnauthorizedAccessException)
        {
            return new List<CalendarEvent>();
        }
    }

    /// <summary>UID をキーに上書き更新する。古い世代では上書きしない（要求 2.3 / 2.6）。</summary>
    internal static List<CalendarEvent> MergeByUid(
        IEnumerable<CalendarEvent> existing, IEnumerable<CalendarEvent> incoming, string sourceId)
    {
        var byKey = new Dictionary<string, CalendarEvent>(StringComparer.Ordinal);

        foreach (var e in existing)
        {
            byKey[KeyOf(e)] = e;
        }

        foreach (var e in incoming)
        {
            var normalized = e.SourceId == sourceId ? e : e.WithSourceId(sourceId);
            var key = KeyOf(normalized);
            if (!byKey.TryGetValue(key, out var current) ||
                CalendarEvent.CompareGeneration(normalized, current) >= 0)
            {
                byKey[key] = normalized;
            }
        }

        return byKey.Values.OrderBy(e => e.Start.Value).ToList();

        static string KeyOf(CalendarEvent e) =>
            e.RecurrenceId is { } rid ? $"{e.Uid}#{rid.ToIcsValue()}" : e.Uid;
    }

    /// <summary>
    /// 期間内同期の対象期間。取り込む予定（例外回を含む各 VEVENT）の開始の最小〜終了の最大。
    /// 予定が 1 件も無ければ null（期間が決まらないため何も同期しない）。
    /// </summary>
    internal static (DateTimeOffset Start, DateTimeOffset End)? SyncPeriodOf(
        IEnumerable<CalendarEvent> incoming, TimeZoneResolver timeZones)
    {
        DateTimeOffset? start = null;
        DateTimeOffset? end = null;
        foreach (var e in incoming)
        {
            var s = timeZones.ToLocal(e.Start);
            var t = timeZones.ToLocal(e.End);
            if (t < s)
            {
                t = s;
            }

            if (start is null || s < start)
            {
                start = s;
            }

            if (end is null || t > end)
            {
                end = t;
            }
        }

        return start is null ? null : (start.Value, end!.Value);
    }

    /// <summary>
    /// 期間内同期。期間内に始まる既存の予定を取り込む予定で置き換え、期間外の予定はそのまま残す。
    ///
    /// - 判定は UID 単位。UID のマスタ（無ければ最も早い回）の開始が期間 [始期, 終期) に入れば期間内とする。
    ///   期間より前に始まる繰り返し予定は、期間内に回があっても期間外として扱う
    /// - 取り込む側にある UID は、期間に関わらずその UID の予定一式（例外回を含む）を置き換える
    /// - 始期と終期が同じ（長さ 0 の予定だけ）の場合は、その時刻に始まる予定を期間内とする
    /// </summary>
    internal static List<CalendarEvent> SyncWithinPeriod(
        IEnumerable<CalendarEvent> existing, IEnumerable<CalendarEvent> incoming, string sourceId,
        TimeZoneResolver timeZones)
    {
        var incomingList = incoming.Select(e => e.SourceId == sourceId ? e : e.WithSourceId(sourceId)).ToList();
        var existingList = existing.ToList();
        if (SyncPeriodOf(incomingList, timeZones) is not { } period)
        {
            return existingList.OrderBy(e => e.Start.Value).ToList();
        }

        var incomingUids = incomingList.Select(e => e.Uid).ToHashSet(StringComparer.Ordinal);
        var kept = existingList
            .GroupBy(e => e.Uid, StringComparer.Ordinal)
            .Where(g => !incomingUids.Contains(g.Key) && !StartsWithin(g))
            .SelectMany(g => g);

        // 同一 UID が取り込む側に重複している場合の勝者決めは、UID マージと同じ規則に任せる。
        return MergeByUid(kept, incomingList, sourceId);

        bool StartsWithin(IEnumerable<CalendarEvent> group)
        {
            var representative = group.FirstOrDefault(e => e.RecurrenceId is null)
                                 ?? group.MinBy(e => e.Start.Value)!;
            var start = timeZones.ToLocal(representative.Start);
            return start >= period.Start && (start < period.End || start == period.Start);
        }
    }

    /// <summary>
    /// マスタを書き出す。内容が現在のファイルと同一なら書かずに false を返す。
    /// 無駄に書き替えると自身の監視が再読み込みを起こし、読み書きの競合で
    /// 起動やインポートが数秒待たされることがあるため。
    /// </summary>
    private static async Task<bool> WriteMasterFileAsync(
        string path, IEnumerable<CalendarEvent> events, string calendarName, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        // 外部プログラムと同じ Atomic Replace 方式で書き出す（要求 6）。
        var text = IcsWriter.Write(events, calendarName);
        if (ReadMasterText(path) is { } current && string.Equals(current, text, StringComparison.Ordinal))
        {
            return false;
        }

        var temp = path + ".tmp";
        await File.WriteAllTextAsync(temp, text, cancellationToken).ConfigureAwait(false);

        // 監視側が読み取り中だと置換に失敗することがあるため短く再試行する。
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Replace(temp, path, null, ignoreMetadataErrors: true);
                }
                else
                {
                    File.Move(temp, path);
                }

                return true;
            }
            catch (IOException) when (attempt < 4)
            {
                await Task.Delay(50 * (attempt + 1), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>マスタの生テキストを読む。読めなければ null。</summary>
    private static string? ReadMasterText(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            using var stream = new FileStream(
                path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, System.Text.Encoding.UTF8, true);
            return reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void SaveSettings()
    {
        try
        {
            // 購読ファイルの自動取り込みと UI 操作から同時に呼ばれるため、書き込みごと直列化する。
            lock (_sync)
            {
                _settings.Sources = _sources.Select(CalendarSourceSetting.From).ToList();
                _settingsStore.Save(_settings);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error?.Invoke(this, new SourceErrorEventArgs
            {
                SourceId = string.Empty,
                Message = "設定を保存できませんでした。",
                Exception = ex,
            });
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Subscriptions.ImportRequested -= OnImportRequested;
        Subscriptions.Dispose();
    }
}
