using System.Collections.ObjectModel;
using Calendar.Core.Models;
using Calendar.Core.Services;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.System;
using Windows.UI;

namespace Calendar.App;

public enum CalendarViewMode
{
    Month,
    Week,
    Day,
    Agenda,
}

public sealed partial class MainWindow : Window
{
    /// <summary>週・日表示の 1 時間あたりの高さ（px）。</summary>
    private const double HourHeight = 48;

    /// <summary>予定ブロックの最小高さ（px）。タイトル 1 行が収まる高さ。</summary>
    private const double MinBlockHeight = 20;

    private static readonly SolidColorBrush TransparentBrush =
        new(Color.FromArgb(0, 0, 0, 0));

    private readonly CalendarService _service = App.Calendar;
    private readonly ObservableCollection<ScheduleItem> _scheduleItems = new();

    /// <summary>月グリッドのセル。選択変更時に全体を再構築せず、対象セルだけ描き替えるために保持する。</summary>
    private readonly List<(DateOnly Date, Border Cell)> _monthCells = new();

    /// <summary>キーワード・カテゴリによる色分けの解決器。設定変更時に作り直す。</summary>
    private EventColorResolver _colors = new();

    /// <summary>月表示のセルに収まる件数。高さが変わったときだけ描き直す。</summary>
    private int _monthCapacity = -1;

    /// <summary>ビュー上に描いた予定の要素。選択枠の付け外しに使う。</summary>
    private readonly List<(string Key, Border Element)> _eventElements = new();

    /// <summary>選択中の予定。月・週・日・一覧のどのビューでも共通で扱う。</summary>
    private string? _selectedEventKey;

    /// <summary>予定の表示に使うフォント。null ならシステム既定に任せる。</summary>
    private FontFamily? _eventFont;

    /// <summary>選択中のカラーテーマ。曜日・祝日・罫線・強調色の出どころ。</summary>
    private ColorPreset _preset = ColorPresets.Default;

    private CalendarViewMode _viewMode = CalendarViewMode.Month;
    private DateOnly _anchor = DateOnly.FromDateTime(DateTime.Today);
    private DateOnly _selected = DateOnly.FromDateTime(DateTime.Today);
    private bool _initialized;

    /// <summary>開いている設定画面。二重に開かないため、またメインウィンドウと一緒に閉じるために持つ。</summary>
    private SettingsWindow? _settingsWindow;

    public MainWindow()
    {
        InitializeComponent();
        Title = "Calendar";
        ScheduleList.ItemsSource = _scheduleItems;
        MonthViewButton.IsChecked = true;

        SidePaneSplitter.Target = SidePaneColumn;
        SidePaneSplitter.ResizeCompleted += (_, width) => _service.SidePaneWidth = width;
        ViewHost.SizeChanged += OnViewHostSizeChanged;

        // Activate() より前に見た目を確定させる。ウィンドウ表示後に適用すると、
        // アイコン無し・テーマ未反映の OS 既定タイトルバーが一瞬見えてしまう。
        // 設定は App が読み込み済み（フォントの暗黙スタイルを要素生成前に効かせるため）。
        ApplyChrome();
        _colors = _service.CreateColorResolver();
        ApplyTheme(_service.Theme);
        ApplyTitleBarMode();
        ApplyWindowIcon(AppWindowOrNull);
        RestoreWindowPlacement();

        // レイアウトが決まらないとボタンの位置が出ないため、大きさが変わるたびに引き直す。
        CommandBar.SizeChanged += (_, _) =>
        {
            UpdateCaptionInset();
            UpdateTitleBarDragRegions();
        };

        RootGrid.Loaded += OnLoaded;
        Closed += OnClosed;
    }

    private AppWindow? AppWindowOrNull
    {
        get
        {
            try
            {
                var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
                return AppWindow.GetFromWindowId(Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd));
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;

        _service.Changed += OnCalendarChanged;
        _service.Error += OnCalendarError;
        _service.Loaded += OnCalendarLoaded;

        // テーマが「システム設定」のとき OS 側の切り替えにタイトルバーも追従させる。
        // 罫線の色はテーマから計算しているため、描き直しも合わせて行う。
        RootGrid.ActualThemeChanged += (_, _) =>
        {
            ApplyTitleBarTheme();
            Render();
        };

        // 矢印キーを受け取るためにルートへフォーカスを置く。
        // 月のセルは Border でフォーカスを持てないため、置かないとキーが届かない。
        RootGrid.IsTabStop = true;
        RootGrid.UseSystemFocusVisuals = false;
        RootGrid.PreviewKeyDown += OnRootPreviewKeyDown;
        RootGrid.Focus(FocusState.Programmatic);

        // レイアウト確定後でないとボタンの位置が取れないため、ここで引き直す。
        UpdateCaptionInset();
        UpdateTitleBarDragRegions();

        // 空のカレンダーを先に描いておき、購読の完了を待たずに画面を成立させる。
        Render();

        await App.EnsureStartedAsync();
        Render();

        // 起動時の読み込みで一時的に確保した領域を返す。
        MemoryTrimmer.Request();
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        SaveWindowPlacement();
        // 常駐中はメインウィンドウを閉じてもアプリが残るため、設定画面も一緒に閉じる
        // （閉じたウィンドウへ設定の反映を送らないように）。
        _settingsWindow?.Close();
        _service.Changed -= OnCalendarChanged;
        _service.Error -= OnCalendarError;
        _service.Loaded -= OnCalendarLoaded;
    }

    // ---------------------------------------------------------------- テーマ

    public void ApplyTheme(AppTheme theme)
    {
        // カラーテーマが明暗を決めるプリセットのときは、そちらを優先する。
        // ライト用の配色をダークで表示しても読みづらくなるだけのため。
        RootGrid.RequestedTheme = _preset.Base switch
        {
            PresetBase.Light => ElementTheme.Light,
            PresetBase.Dark => ElementTheme.Dark,
            _ => theme switch
            {
                AppTheme.Light => ElementTheme.Light,
                AppTheme.Dark => ElementTheme.Dark,
                _ => ElementTheme.Default,
            },
        };

        ApplyTitleBarTheme();
    }

    /// <summary>
    /// タイトルバーはシステムが描画するため、コンテンツの RequestedTheme に追従しない。
    /// 実効テーマ（System 指定時は OS 設定）とカラーテーマをタイトルバーへ明示的に反映する。
    /// </summary>
    private void ApplyTitleBarTheme()
    {
        var titleBar = AppWindowOrNull?.TitleBar;
        if (titleBar is null)
        {
            return;
        }

        var isDark = RootGrid.ActualTheme == ElementTheme.Dark;
        titleBar.PreferredTheme = isDark ? TitleBarTheme.Dark : TitleBarTheme.Light;
        ApplyCaptionColors(titleBar, isDark, _preset, _service.UseCustomTitleBar);
    }

    /// <summary>
    /// 最小化・最大化・閉じるボタンの配色。カラーテーマの文字色に合わせる。
    /// ボタン自体は OS が描くため、スナップレイアウトなどの Windows の機能はそのまま使える。
    /// </summary>
    internal static void ApplyCaptionColors(
        AppWindowTitleBar titleBar, bool isDark, ColorPreset preset, bool transparentBackground)
    {
        var foreground = preset.TextPrimary is null
            ? (isDark ? Microsoft.UI.Colors.White : Color.FromArgb(255, 26, 26, 26))
            : ParseColor(preset.TextPrimary);
        var inactive = preset.TextSecondary is null
            ? Color.FromArgb(255, 141, 141, 141)
            : ParseColor(preset.TextSecondary);

        titleBar.ButtonForegroundColor = foreground;
        titleBar.ButtonInactiveForegroundColor = inactive;

        // ホバー・押下は指定しない。AppWindowTitleBar には閉じるボタンだけを分ける API が無く、
        // 指定すると 3 つとも同じ色になって閉じるの赤が消えてしまう。
        // 未指定なら OS 既定（閉じる=赤 / 最小化・最大化=PreferredTheme に沿った色）が使われる。
        titleBar.ButtonHoverBackgroundColor = null;
        titleBar.ButtonHoverForegroundColor = null;
        titleBar.ButtonPressedBackgroundColor = null;
        titleBar.ButtonPressedForegroundColor = null;

        if (transparentBackground)
        {
            // 独自タイトルバーではコマンドバーの背景を透かす。
            titleBar.ButtonBackgroundColor = Color.FromArgb(0, 0, 0, 0);
            titleBar.ButtonInactiveBackgroundColor = Color.FromArgb(0, 0, 0, 0);
            titleBar.BackgroundColor = null;
            titleBar.InactiveBackgroundColor = null;
            return;
        }

        // OS 標準のタイトルバーでも、カラーテーマの背景・文字色があれば合わせる。
        var background = preset.Background is null ? (Color?)null : ParseColor(preset.Background);
        titleBar.BackgroundColor = background;
        titleBar.InactiveBackgroundColor = background;
        titleBar.ButtonBackgroundColor = background;
        titleBar.ButtonInactiveBackgroundColor = background;
        titleBar.ForegroundColor = preset.TextPrimary is null ? null : foreground;
        titleBar.InactiveForegroundColor = preset.TextSecondary is null ? null : inactive;
    }

    // ------------------------------------------------------ 独自タイトルバー

    /// <summary>
    /// タイトルバーの方式を設定に合わせる。
    ///
    /// 独自タイトルバーでは、コマンドバーをタイトルバー領域へ広げて
    /// アイコンとタイトル文字を出さない。最小化・最大化・閉じるは OS が描くボタンをそのまま使い、
    /// 配色だけカラーテーマへ合わせる（自前で描くとスナップレイアウトが使えなくなるため）。
    /// </summary>
    private void ApplyTitleBarMode()
    {
        var custom = _service.UseCustomTitleBar;
        ExtendsContentIntoTitleBar = custom;
        SetTitleBar(custom ? CommandBar : null);
        UpdateCaptionInset();
        UpdateTitleBarDragRegions();
        ApplyTitleBarTheme();
    }

    /// <summary>
    /// コマンドバー右端のボタン群が、OS が描くボタンの下に潜り込まないよう内側へ寄せる。
    ///
    /// コマンドバー自体の Padding を広げてはいけない。列構成が「* | Auto | *」で
    /// 中央の表示切替をウィンドウ中央に固定しているため、左右の余白が非対称になると
    /// 中央列ごと寄ってしまう。
    /// </summary>
    private void UpdateCaptionInset()
    {
        var titleBar = AppWindowOrNull?.TitleBar;
        var scale = RootGrid.XamlRoot?.RasterizationScale ?? 1.0;
        var inset = _service.UseCustomTitleBar && titleBar is not null && scale > 0
            ? titleBar.RightInset / scale
            : 0;

        CommandBarRightGroup.Margin = new Thickness(0, 0, inset, 0);
    }

    /// <summary>
    /// コマンドバー全体をドラッグ領域にしたうえで、ボタンの位置だけ入力を通す。
    /// こうしないとボタンが押せず、逆に指定しないと余白でウィンドウを動かせない。
    /// </summary>
    private void UpdateTitleBarDragRegions()
    {
        var appWindow = AppWindowOrNull;
        if (appWindow is null)
        {
            return;
        }

        var source = InputNonClientPointerSource.GetForWindowId(appWindow.Id);
        if (!_service.UseCustomTitleBar)
        {
            source.ClearRegionRects(NonClientRegionKind.Passthrough);
            return;
        }

        var scale = RootGrid.XamlRoot?.RasterizationScale ?? 1.0;
        var rects = new List<Windows.Graphics.RectInt32>();
        foreach (var button in InteractiveChildren(CommandBar))
        {
            if (button.ActualWidth <= 0 || button.ActualHeight <= 0)
            {
                continue;
            }

            var origin = button.TransformToVisual(RootGrid).TransformPoint(new Windows.Foundation.Point(0, 0));
            rects.Add(new Windows.Graphics.RectInt32(
                (int)Math.Round(origin.X * scale),
                (int)Math.Round(origin.Y * scale),
                (int)Math.Round(button.ActualWidth * scale),
                (int)Math.Round(button.ActualHeight * scale)));
        }

        if (rects.Count == 0)
        {
            source.ClearRegionRects(NonClientRegionKind.Passthrough);
            return;
        }

        source.SetRegionRects(NonClientRegionKind.Passthrough, rects.ToArray());
    }

    private static IEnumerable<FrameworkElement> InteractiveChildren(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ButtonBase button)
            {
                yield return button;
                continue;
            }

            foreach (var nested in InteractiveChildren(child))
            {
                yield return nested;
            }
        }
    }

    // ---------------------------------------------------------------- アイコン

    /// <summary>
    /// タイトルバーのアイコンを設定する。exe 埋め込みのアイコンは自動では
    /// ウィンドウへ反映されないため、出力へコピーした .ico を明示的に指定する。
    /// 設定画面で選んだアイコン（<see cref="AppIcons"/>）を使い、無ければ既定へ戻す。
    /// 同じアイコンを、起動中のタスクバーのボタンと、これからピン留めしたときのアイコンにも使う。
    /// そのため、アイコンの選択肢ごとの AppUserModelID をウィンドウに付ける（<see cref="WindowAppIdentity"/>）。
    /// </summary>
    internal static void ApplyWindowIcon(AppWindow? appWindow)
    {
        if (appWindow is null)
        {
            return;
        }

        var resolved = AppIcons.ResolveAvailable(
            App.Calendar.AppIconId, System.IO.Path.Combine(AppContext.BaseDirectory, "Assets"));
        var path = resolved?.Path;
        WindowAppIdentity.Apply(
            Microsoft.UI.Win32Interop.GetWindowFromWindowId(appWindow.Id),
            path,
            resolved?.Option.AppUserModelId ?? AppIcons.Resolve(App.Calendar.AppIconId).AppUserModelId);
        if (path is null)
        {
            return;
        }

        try
        {
            appWindow.SetIcon(path);

            // SetIcon は小アイコンにも 32px のフレームを渡し、タイトルバーで縮めて描かれて潰れる。
            // 表示倍率に合った大きさのフレームで小・大を設定し直す。
            WindowIcons.Apply(Microsoft.UI.Win32Interop.GetWindowFromWindowId(appWindow.Id), path);
        }
        catch (Exception)
        {
            // アイコンは装飾なので、失敗しても起動は継続する。
        }
    }

    // -------------------------------------------------------- ウィンドウ状態

    private void RestoreWindowPlacement()
    {
        var placement = _service.WindowPlacement;
        var appWindow = AppWindowOrNull;
        if (appWindow is null)
        {
            return;
        }

        if (placement is null)
        {
            appWindow.Resize(new Windows.Graphics.SizeInt32(1200, 780));
            return;
        }

        var width = Math.Max(720, placement.Width);
        var height = Math.Max(520, placement.Height);
        appWindow.MoveAndResize(new Windows.Graphics.RectInt32(placement.X, placement.Y, width, height));

        // 画面外に復元された場合は中央へ寄せる。
        var area = DisplayArea.GetFromWindowId(appWindow.Id, DisplayAreaFallback.Nearest);
        if (placement.X + width < area.WorkArea.X || placement.X > area.WorkArea.X + area.WorkArea.Width ||
            placement.Y + height < area.WorkArea.Y || placement.Y > area.WorkArea.Y + area.WorkArea.Height)
        {
            appWindow.Move(new Windows.Graphics.PointInt32(
                area.WorkArea.X + ((area.WorkArea.Width - width) / 2),
                area.WorkArea.Y + ((area.WorkArea.Height - height) / 2)));
        }
    }

    private void SaveWindowPlacement()
    {
        var appWindow = AppWindowOrNull;
        if (appWindow is null)
        {
            return;
        }

        _service.WindowPlacement = new WindowPlacement
        {
            X = appWindow.Position.X,
            Y = appWindow.Position.Y,
            Width = appWindow.Size.Width,
            Height = appWindow.Size.Height,
        };
    }

    // ------------------------------------------------------------ イベント処理

    private void OnCalendarChanged(object? sender, ChangeSet e) =>
        DispatcherQueue.TryEnqueue(() =>
        {
            Render();
            // 取り込みは購読ファイル全体を読んで解析するため、一時領域が大きい。
            MemoryTrimmer.Request();
        });

    private void OnCalendarLoaded(object? sender, SourceLoadedEventArgs e) =>
        DispatcherQueue.TryEnqueue(UpdateStatus);

    private void OnCalendarError(object? sender, SourceErrorEventArgs e) =>
        DispatcherQueue.TryEnqueue(() => ErrorText.Text = $"⚠ {e.Message}（前回の表示を保持しています）");

    private void OnPreviousClick(object sender, RoutedEventArgs e) => Shift(-1);

    private void OnNextClick(object sender, RoutedEventArgs e) => Shift(1);

    private void OnTodayClick(object sender, RoutedEventArgs e)
    {
        _anchor = DateOnly.FromDateTime(DateTime.Today);
        _selected = _anchor;
        Render();
    }

    /// <summary>指定した日へ移り、その日を選ぶ（通知のクリックから使う）。</summary>
    internal void GoToDate(DateOnly date)
    {
        _anchor = date;
        _selected = date;

        // 開いた直後でまだ描いていなければ、OnLoaded がこの日で描く。
        if (_initialized)
        {
            Render();
        }
    }

    private async void OnReloadClick(object sender, RoutedEventArgs e)
    {
        ErrorText.Text = string.Empty;
        await _service.ReloadAllAsync();
        Render();
    }

    private void OnSettingsClick(object sender, RoutedEventArgs e)
    {
        if (_settingsWindow is not null)
        {
            _settingsWindow.Activate();
            return;
        }

        var window = new SettingsWindow(_service, this);
        _settingsWindow = window;
        // 設定画面は予定一覧などを抱えるため、閉じたら返す。
        window.Closed += (_, _) =>
        {
            _settingsWindow = null;
            MemoryTrimmer.Request();
        };
        window.Activate();
    }

    private void OnViewButtonClick(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton button || button.Tag is not string tag)
        {
            return;
        }

        _viewMode = Enum.Parse<CalendarViewMode>(tag);
        Render();
    }

    private void Shift(int direction)
    {
        _anchor = _viewMode switch
        {
            CalendarViewMode.Month => _anchor.AddMonths(direction),
            CalendarViewMode.Week => _anchor.AddDays(7 * direction),
            CalendarViewMode.Day => _anchor.AddDays(direction),
            _ => _anchor.AddDays(30 * direction),
        };

        if (_viewMode != CalendarViewMode.Month)
        {
            _selected = _anchor;
        }

        Render();
    }

    // ------------------------------------------------------------------ 描画

    private void Render()
    {
        MonthViewButton.IsChecked = _viewMode == CalendarViewMode.Month;
        WeekViewButton.IsChecked = _viewMode == CalendarViewMode.Week;
        DayViewButton.IsChecked = _viewMode == CalendarViewMode.Day;
        AgendaViewButton.IsChecked = _viewMode == CalendarViewMode.Agenda;

        ViewHost.Children.Clear();
        _monthCells.Clear();
        _eventElements.Clear();
        switch (_viewMode)
        {
            case CalendarViewMode.Month:
                RenderMonth();
                break;
            case CalendarViewMode.Week:
                RenderWeek();
                break;
            case CalendarViewMode.Day:
                RenderDay();
                break;
            default:
                RenderAgenda();
                break;
        }

        UpdateSchedulePane();
        UpdateStatus();
    }

    private (DateTimeOffset From, DateTimeOffset To) LocalRange(DateOnly from, DateOnly toExclusive)
    {
        var tz = _service.Store.TimeZones.LocalTimeZone;
        var start = from.ToDateTime(TimeOnly.MinValue);
        var end = toExclusive.ToDateTime(TimeOnly.MinValue);
        return (new DateTimeOffset(start, tz.GetUtcOffset(start)),
            new DateTimeOffset(end, tz.GetUtcOffset(end)));
    }

    private Dictionary<DateOnly, List<EventOccurrence>> LoadOccurrences(DateOnly from, DateOnly toExclusive)
    {
        var (start, end) = LocalRange(from, toExclusive);
        var map = new Dictionary<DateOnly, List<EventOccurrence>>();

        foreach (var occurrence in _service.GetOccurrences(start, end))
        {
            // 複数日にまたがる予定は各日に載せる。
            var first = DateOnly.FromDateTime(occurrence.Start.DateTime);
            var lastMoment = occurrence.End > occurrence.Start ? occurrence.End.AddTicks(-1) : occurrence.Start;
            var last = DateOnly.FromDateTime(lastMoment.DateTime);
            if (last < first)
            {
                last = first;
            }

            for (var d = first; d <= last; d = d.AddDays(1))
            {
                if (d < from || d >= toExclusive)
                {
                    continue;
                }

                if (!map.TryGetValue(d, out var list))
                {
                    list = new List<EventOccurrence>();
                    map[d] = list;
                }

                list.Add(occurrence);
            }
        }

        return map;
    }

    private Dictionary<DateOnly, string> LoadHolidays(DateOnly from, DateOnly toExclusive)
    {
        var result = new Dictionary<DateOnly, string>();
        var ids = _service.Sources.Where(s => s.IsHolidayCalendar && s.IsVisible)
            .Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        if (ids.Count == 0)
        {
            return result;
        }

        var (start, end) = LocalRange(from, toExclusive);
        foreach (var occurrence in _service.Store.GetOccurrences(start, end, ids.Contains))
        {
            var date = DateOnly.FromDateTime(occurrence.Start.DateTime);
            result.TryAdd(date, occurrence.Summary);
        }

        return result;
    }

    private void RenderMonth()
    {
        var firstOfMonth = new DateOnly(_anchor.Year, _anchor.Month, 1);
        // 日曜始まり。基本は 5 週で、月の日付が収まらないときだけ 6 週にする。
        // 収まる本数の計算が行数に依存するため、先に決めておく。
        _monthWeeks = MonthCellLayout.WeekCount(_anchor.Year, _anchor.Month);
        var cellCount = _monthWeeks * 7;
        var gridStart = firstOfMonth.AddDays(-(int)firstOfMonth.DayOfWeek);
        var gridEnd = gridStart.AddDays(cellCount);

        PeriodTitle.Text = $"{_anchor.Year}年{_anchor.Month}月";

        var occurrences = LoadOccurrences(gridStart, gridEnd);
        var holidays = LoadHolidays(gridStart, gridEnd);
        var today = DateOnly.FromDateTime(DateTime.Today);
        _monthCapacity = MonthCellChipCapacity();

        var grid = new Grid();
        for (var i = 0; i < 7; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var i = 0; i < _monthWeeks; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        }

        var dayNames = new[] { "日", "月", "火", "水", "木", "金", "土" };
        for (var col = 0; col < 7; col++)
        {
            var header = new TextBlock
            {
                Text = dayNames[col],
                FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 4),
                Foreground = WeekdayBrush(col, false),
            };
            Grid.SetColumn(header, col);
            Grid.SetRow(header, 0);
            grid.Children.Add(header);
        }

        for (var index = 0; index < cellCount; index++)
        {
            var date = gridStart.AddDays(index);
            var isHoliday = holidays.ContainsKey(date);
            var cell = BuildMonthCell(date, occurrences.GetValueOrDefault(date), isHoliday,
                date.Month == _anchor.Month, date == today, date == _selected);
            Grid.SetColumn(cell, index % 7);
            Grid.SetRow(cell, (index / 7) + 1);
            grid.Children.Add(cell);
        }

        ViewHost.Children.Add(grid);
    }

    /// <summary>月表示のセル内の余白（Padding 上下 3 + 枠線）。</summary>
    private const double MonthCellChrome = 7;

    /// <summary>月表示の各要素の縦の間隔（StackPanel.Spacing）。</summary>
    private const double MonthCellSpacing = 2;

    /// <summary>予定バーの選択枠の太さ。高さを消費しないよう Margin で相殺する。</summary>
    private const double ChipBorder = 1.5;

    /// <summary>表示中の月グリッドの週数（5 または 6）。セルの高さの計算に使う。</summary>
    private int _monthWeeks = MonthCellLayout.PreferredWeeks;

    /// <summary>実測した月表示の寸法。フォントで変わるため、設定変更時に測り直す。</summary>
    private double _monthHeaderHeight;
    private double _monthDayNumberHeight;
    private double _monthChipPitch;

    /// <summary>
    /// 月表示の寸法を実測する。予定バーや日付の高さはフォントで変わるため、
    /// 固定値にすると「他 N 件」がセルからはみ出す（0.4.0 で選択枠を足したときに顕在化した）。
    /// </summary>
    private void MeasureMonthMetrics()
    {
        var infinite = new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity);

        // 曜日見出し: BuildMonthHeader と同じ書式 + 下マージン 4
        var header = new TextBlock { Text = "日", FontSize = 12 };
        ApplyUiFont(header);
        header.Measure(infinite);
        _monthHeaderHeight = Math.Ceiling(header.DesiredSize.Height) + 4;

        // 日付: BuildMonthCell と同じ書式。今日の丸印は同じ高さに収まる
        var day = new TextBlock
        {
            Text = "30",
            FontSize = 12,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
        };
        ApplyUiFont(day);
        day.Measure(infinite);
        _monthDayNumberHeight = Math.Ceiling(day.DesiredSize.Height) + MonthCellSpacing;

        // 予定バー: BuildEventChip と同じ書式。選択枠は Margin で相殺するため高さに含めない
        var chip = new TextBlock { Text = "00:00 予定", FontSize = 11 };
        ApplyEventFont(chip);
        chip.Measure(infinite);
        _monthChipPitch = Math.Ceiling(chip.DesiredSize.Height) + MonthCellSpacing;
    }

    /// <summary>
    /// 月表示 1 セルに収まる予定バーの本数。ウィンドウの高さに追従させる。
    /// レイアウト前（高さ 0）は控えめな既定値を返し、SizeChanged で描き直す。
    /// 超過時は最後の 1 本を「他 N 件」（バーより低い）に置き換えるため、同じ本数で収まる。
    /// </summary>
    private int MonthCellChipCapacity()
    {
        var host = ViewHost.ActualHeight;
        if (host <= 0)
        {
            return 3;
        }

        if (_monthChipPitch <= 0)
        {
            MeasureMonthMetrics();
        }

        var rowHeight = (host - _monthHeaderHeight) / _monthWeeks;
        return MonthCellLayout.Capacity(rowHeight, MonthCellChrome, _monthDayNumberHeight, _monthChipPitch);
    }

    private Border BuildMonthCell(
        DateOnly date,
        List<EventOccurrence>? occurrences,
        bool isHoliday,
        bool inMonth,
        bool isToday,
        bool isSelected)
    {
        var panel = new StackPanel { Spacing = 2 };

        var dayText = new TextBlock
        {
            Text = date.Day.ToString(),
            FontSize = 12,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = WeekdayBrush((int)date.DayOfWeek, isHoliday),
            Opacity = inMonth ? 1.0 : 0.4,
        };

        var dayHost = new Border
        {
            Child = dayText,
            Padding = new Thickness(5, 0, 5, 0),
            CornerRadius = new CornerRadius(9),
            HorizontalAlignment = HorizontalAlignment.Left,
        };

        if (isToday)
        {
            var accent = AccentBrush();
            dayHost.Background = accent;
            dayText.Foreground = accent is SolidColorBrush solid
                ? new SolidColorBrush(ContrastText(solid.Color))
                : new SolidColorBrush(Microsoft.UI.Colors.White);
        }

        panel.Children.Add(dayHost);

        if (occurrences is not null && occurrences.Count > 0)
        {
            // セルに収まる件数はウィンドウの高さで変わるため、実測値から求める。
            var capacity = _monthCapacity > 0 ? _monthCapacity : MonthCellChipCapacity();
            var shown = MonthCellLayout.Shown(occurrences.Count, capacity);

            foreach (var occurrence in occurrences.Take(shown))
            {
                panel.Children.Add(BuildEventChip(occurrence, date));
            }

            if (occurrences.Count > shown)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = $"他 {occurrences.Count - shown} 件",
                    FontSize = 10,
                    Opacity = 0.6,
                    Margin = new Thickness(2, 0, 0, 0),
                });
            }
        }

        var border = new Border
        {
            Child = panel,
            Padding = new Thickness(3),
            BorderThickness = new Thickness(0.5),
            BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
            Tag = date,
            // Background が null の要素はヒットテスト対象外になり、セルの余白を
            // クリックしても反応しない。透明のブラシを敷いてセル全体で受け取る。
            Background = isHoliday
                ? new SolidColorBrush(Color.FromArgb(20, SundayColor.R, SundayColor.G, SundayColor.B))
                : TransparentBrush,
        };

        border.Tapped += (_, _) => SelectDate(date);
        border.DoubleTapped += async (_, _) => await AddEventAsync(date);
        border.RightTapped += (_, e) =>
        {
            SelectDate(date);
            ShowAddEventMenu(border, e.GetPosition(border), date);
        };

        _monthCells.Add((date, border));
        if (isSelected)
        {
            ApplyCellSelection(border, true);
        }

        return border;
    }

    private void ApplyCellSelection(Border cell, bool selected)
    {
        cell.BorderThickness = new Thickness(selected ? 1.5 : 0.5);
        cell.BorderBrush = selected
            ? AccentBrush()
            : (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"];
    }

    /// <summary>
    /// 日付選択。月グリッド全体を作り直すと 35〜42 セルの再構築と期間の再クエリが走り
    /// 反応が鈍くなるため、選択枠と右ペインだけを更新する。
    /// </summary>
    private void SelectDate(DateOnly date)
    {
        if (_selected == date)
        {
            return;
        }

        var previous = _selected;
        _selected = date;

        foreach (var (cellDate, cell) in _monthCells)
        {
            if (cellDate == previous)
            {
                ApplyCellSelection(cell, false);
            }
            else if (cellDate == date)
            {
                ApplyCellSelection(cell, true);
            }
        }

        UpdateSchedulePane();
    }

    private Border BuildEventChip(EventOccurrence occurrence, DateOnly date)
    {
        var label = occurrence.IsAllDay
            ? occurrence.Summary
            : $"{occurrence.Start:HH:mm} {occurrence.Summary}";

        var color = EventColor(occurrence);
        var text = new TextBlock
        {
            Text = label,
            FontSize = 11,
            Foreground = ContrastBrush(color),
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap,
        };
        ApplyEventFont(text);

        var chip = new Border
        {
            Background = new SolidColorBrush(color),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(3, 0, 3, 0),
            Child = text,
            // 選択枠（AttachEventInteraction で付ける 1.5px）を上下の負のマージンで相殺し、
            // バーの高さと間隔を枠が無いときと同じに保つ。枠は隣との余白（2px）に描かれる。
            Margin = new Thickness(0, -ChipBorder, 0, -ChipBorder),
        };

        AttachEventInteraction(chip, occurrence, date);
        return chip;
    }

    private void RenderWeek()
    {
        var weekStart = _anchor.AddDays(-(int)_anchor.DayOfWeek);
        PeriodTitle.Text = $"{weekStart:yyyy年M月d日} - {weekStart.AddDays(6):M月d日}";
        ViewHost.Children.Add(BuildTimeGrid(weekStart, 7));
    }

    private void RenderDay()
    {
        _selected = _anchor;
        PeriodTitle.Text = $"{_anchor:yyyy年M月d日} ({"日月火水木金土"[(int)_anchor.DayOfWeek]})";
        ViewHost.Children.Add(BuildTimeGrid(_anchor, 1));
    }

    /// <summary>
    /// 週表示・日表示の時間軸レイアウト。
    /// 上から「日付ヘッダ」「終日帯」「0〜24時のタイムグリッド」の 3 段で構成する。
    /// </summary>
    private FrameworkElement BuildTimeGrid(DateOnly start, int dayCount)
    {
        var end = start.AddDays(dayCount);
        var occurrences = LoadOccurrences(start, end);
        var holidays = LoadHolidays(start, end);
        var stroke = GridLineBrush();

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new Border
        {
            Child = BuildDayHeaderRow(start, dayCount, holidays),
            BorderThickness = new Thickness(0, 0, 0, 1),
            BorderBrush = stroke,
        };
        Grid.SetRow(header, 0);
        root.Children.Add(header);

        var allDay = new Border
        {
            Child = BuildAllDayBand(start, dayCount, occurrences),
            BorderThickness = new Thickness(0, 0, 0, 1),
            BorderBrush = stroke,
        };
        Grid.SetRow(allDay, 1);
        root.Children.Add(allDay);

        var body = BuildHourBody(start, dayCount, occurrences);
        Grid.SetRow(body, 2);
        root.Children.Add(body);

        return root;
    }

    /// <summary>時刻ラベル列 + 日付列 の列定義を持つ Grid。</summary>
    private static Grid CreateTimeColumns(int dayCount)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
        for (var i = 0; i < dayCount; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        return grid;
    }

    private Grid BuildDayHeaderRow(DateOnly start, int dayCount, Dictionary<DateOnly, string> holidays)
    {
        var grid = CreateTimeColumns(dayCount);
        var today = DateOnly.FromDateTime(DateTime.Today);

        for (var i = 0; i < dayCount; i++)
        {
            var date = start.AddDays(i);
            var isHoliday = holidays.ContainsKey(date);
            var brush = WeekdayBrush((int)date.DayOfWeek, isHoliday);

            var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            panel.Children.Add(new TextBlock
            {
                Text = "日月火水木金土"[(int)date.DayOfWeek].ToString(),
                FontSize = 11,
                Foreground = brush,
                HorizontalAlignment = HorizontalAlignment.Center,
            });
            panel.Children.Add(new TextBlock
            {
                Text = date.Day.ToString(),
                FontSize = 18,
                FontWeight = date == today
                    ? Microsoft.UI.Text.FontWeights.Bold
                    : Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = brush,
                HorizontalAlignment = HorizontalAlignment.Center,
            });

            if (isHoliday)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = holidays[date],
                    FontSize = 10,
                    Foreground = new SolidColorBrush(SundayColor),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });
            }

            var cell = new Border
            {
                Child = panel,
                Padding = new Thickness(2, 4, 2, 6),
                Background = TransparentBrush,
            };
            cell.Tapped += (_, _) => SelectDate(date);

            Grid.SetColumn(cell, i + 1);
            grid.Children.Add(cell);
        }

        return grid;
    }

    /// <summary>終日・複数日にまたがる予定は時間軸に置けないため、上部の帯にまとめる。</summary>
    private Grid BuildAllDayBand(
        DateOnly start, int dayCount, Dictionary<DateOnly, List<EventOccurrence>> occurrences)
    {
        var grid = CreateTimeColumns(dayCount);

        var label = new TextBlock
        {
            Text = "終日",
            FontSize = 10.67,
            Opacity = 0.7,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 4, 6, 0),
        };
        Grid.SetColumn(label, 0);
        grid.Children.Add(label);

        for (var i = 0; i < dayCount; i++)
        {
            var date = start.AddDays(i);
            // 余白でも操作を受けられるよう透明の背景を敷く（null だとヒットテスト対象外）。
            var panel = new StackPanel
            {
                Spacing = 2,
                Margin = new Thickness(1, 3, 1, 3),
                MinHeight = 18,
                Background = TransparentBrush,
            };
            panel.DoubleTapped += async (_, _) => await AddEventAsync(date, allDay: true);
            panel.RightTapped += (_, e) =>
            {
                SelectDate(date);
                ShowAddEventMenu(panel, e.GetPosition(panel), date, allDay: true);
            };
            foreach (var occurrence in occurrences.GetValueOrDefault(date) ?? new List<EventOccurrence>())
            {
                if (IsAllDayLike(occurrence))
                {
                    panel.Children.Add(BuildEventChip(occurrence, date));
                }
            }

            Grid.SetColumn(panel, i + 1);
            grid.Children.Add(panel);
        }

        return grid;
    }

    private ScrollViewer BuildHourBody(
        DateOnly start, int dayCount, Dictionary<DateOnly, List<EventOccurrence>> occurrences)
    {
        var grid = CreateTimeColumns(dayCount);
        grid.Height = 24 * HourHeight;

        var labels = new Grid();
        for (var h = 0; h < 24; h++)
        {
            labels.RowDefinitions.Add(new RowDefinition { Height = new GridLength(HourHeight) });
        }

        for (var h = 0; h < 24; h++)
        {
            var text = new TextBlock
            {
                Text = $"{h}:00",
                FontSize = 10.67,
                Opacity = 0.6,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                // 罫線の位置に合わせてラベルの中心を線上へ寄せる（0 時のみ切れないよう下げる）。
                Margin = new Thickness(0, h == 0 ? 2 : -7, 6, 0),
            };
            Grid.SetRow(text, h);
            labels.Children.Add(text);
        }

        Grid.SetColumn(labels, 0);
        grid.Children.Add(labels);

        for (var i = 0; i < dayCount; i++)
        {
            var date = start.AddDays(i);
            var timed = (occurrences.GetValueOrDefault(date) ?? new List<EventOccurrence>())
                .Where(o => !IsAllDayLike(o))
                .ToList();

            var column = BuildDayTimeColumn(date, timed);
            Grid.SetColumn(column, i + 1);
            grid.Children.Add(column);
        }

        var scroll = new ScrollViewer
        {
            Content = grid,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };

        // 深夜帯ではなく朝から見えるようにする。
        scroll.Loaded += (_, _) => scroll.ChangeView(null, 7 * HourHeight, null, true);
        return scroll;
    }

    private Grid BuildDayTimeColumn(DateOnly date, List<EventOccurrence> timed)
    {
        var stroke = GridLineBrush();

        var host = new Grid
        {
            BorderThickness = new Thickness(1, 0, 0, 0),
            BorderBrush = stroke,
            Background = TransparentBrush,
        };
        host.Tapped += (_, _) => SelectDate(date);
        // 押した位置の時間帯（1 時間単位）から始まる予定を追加する。
        int HourAt(Windows.Foundation.Point p) => Math.Clamp((int)(p.Y / HourHeight), 0, 23);
        host.DoubleTapped += async (_, e) => await AddEventAsync(date, HourAt(e.GetPosition(host)));
        host.RightTapped += (_, e) =>
        {
            SelectDate(date);
            var position = e.GetPosition(host);
            ShowAddEventMenu(host, position, date, HourAt(position));
        };

        var lines = new Grid();
        for (var h = 0; h < 24; h++)
        {
            lines.RowDefinitions.Add(new RowDefinition { Height = new GridLength(HourHeight) });
        }

        for (var h = 0; h < 24; h++)
        {
            // 時間の区切りは破線にして、予定の枠と見分けやすくする。
            // Border は破線を描けないため Line を横いっぱいに引き伸ばす。
            var line = new Line
            {
                X1 = 0,
                Y1 = 0,
                X2 = 1,
                Y2 = 0,
                Stretch = Stretch.Fill,
                Stroke = stroke,
                StrokeThickness = 1,
                StrokeDashArray = new DoubleCollection { 4, 3 },
                StrokeDashCap = PenLineCap.Flat,
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            Grid.SetRow(line, h);
            lines.Children.Add(line);
        }

        host.Children.Add(lines);

        var lanes = TimeGridLayout.AssignLanes(timed);

        // 列数は重なりの塊ごとの列数の最小公倍数にする。一日の最大列数へ揃えると、
        // 重なっていない予定まで幅が縮んでしまう。
        var columnTotal = TimeGridLayout.ColumnTotal(lanes);

        var events = new Grid();
        for (var h = 0; h < 24; h++)
        {
            events.RowDefinitions.Add(new RowDefinition { Height = new GridLength(HourHeight) });
        }

        for (var c = 0; c < columnTotal; c++)
        {
            events.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        var midnight = date.ToDateTime(TimeOnly.MinValue);
        foreach (var (occurrence, lane, laneCount) in lanes)
        {
            var startMinutes = Math.Clamp((occurrence.Start.DateTime - midnight).TotalMinutes, 0, (24 * 60) - 15);
            var endMinutes = Math.Clamp((occurrence.End.DateTime - midnight).TotalMinutes,
                startMinutes + 15, 24 * 60);

            var row = (int)(startMinutes / 60);
            var offsetMinutes = startMinutes - (row * 60);
            // 15 分などの短い予定でもタイトルが切れないよう最小高さを確保する。
            var height = Math.Max(MinBlockHeight, (endMinutes - startMinutes) / 60 * HourHeight);

            var blockColor = EventColor(occurrence);
            var block = new Border
            {
                Background = new SolidColorBrush(blockColor),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(4, 1, 4, 1),
                Margin = new Thickness(1, offsetMinutes / 60 * HourHeight, 1, 0),
                Height = height,
                VerticalAlignment = VerticalAlignment.Top,
                Child = BuildTimeBlockContent(occurrence, height, ContrastBrush(blockColor)),
            };

            var span = TimeGridLayout.ColumnSpan(columnTotal, laneCount);
            Grid.SetRow(block, row);
            Grid.SetRowSpan(block, Math.Clamp(
                (int)Math.Ceiling((offsetMinutes + endMinutes - startMinutes) / 60.0), 1, 24 - row));
            Grid.SetColumn(block, Math.Clamp(lane * span, 0, Math.Max(0, columnTotal - span)));
            Grid.SetColumnSpan(block, span);
            AttachEventInteraction(block, occurrence, date);
            events.Children.Add(block);
        }

        host.Children.Add(events);
        return host;
    }

    private StackPanel BuildTimeBlockContent(EventOccurrence occurrence, double height, Brush foreground)
    {
        var panel = new StackPanel();
        var title = new TextBlock
        {
            Text = $"{occurrence.Start:HH:mm} {occurrence.Summary}",
            FontSize = 11,
            Foreground = foreground,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = height >= HourHeight ? TextWrapping.Wrap : TextWrapping.NoWrap,
            MaxLines = height >= HourHeight ? 2 : 1,
        };
        ApplyEventFont(title);
        panel.Children.Add(title);

        // 高さに余裕がある場合だけ場所を出す。
        if (height >= HourHeight * 1.2 && !string.IsNullOrWhiteSpace(occurrence.Location))
        {
            var location = new TextBlock
            {
                Text = occurrence.Location,
                FontSize = 10.67,
                Opacity = 0.85,
                Foreground = foreground,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            ApplyEventFont(location);
            panel.Children.Add(location);
        }

        return panel;
    }

    private static bool IsAllDayLike(EventOccurrence occurrence) =>
        occurrence.IsAllDay || (occurrence.End - occurrence.Start) >= TimeSpan.FromHours(24);

    private void RenderAgenda()
    {
        const int days = 60;
        var from = _anchor;
        var to = _anchor.AddDays(days);
        PeriodTitle.Text = $"{from:yyyy年M月d日} から {days} 日間";

        var occurrences = LoadOccurrences(from, to);
        var holidays = LoadHolidays(from, to);

        var panel = new StackPanel { Spacing = 2 };
        for (var date = from; date < to; date = date.AddDays(1))
        {
            var list = occurrences.GetValueOrDefault(date);
            if (list is null || list.Count == 0)
            {
                continue;
            }

            var header = new TextBlock
            {
                Text = $"{date:yyyy/M/d} ({"日月火水木金土"[(int)date.DayOfWeek]})" +
                       (holidays.TryGetValue(date, out var name) ? $"  {name}" : string.Empty),
                FontSize = 12,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = WeekdayBrush((int)date.DayOfWeek, holidays.ContainsKey(date)),
                Margin = new Thickness(0, 10, 0, 2),
            };
            var headerDate = date;
            header.DoubleTapped += async (_, e) =>
            {
                e.Handled = true;
                await AddEventAsync(headerDate);
            };
            header.RightTapped += (_, e) =>
            {
                e.Handled = true;
                SelectDate(headerDate);
                ShowAddEventMenu(header, e.GetPosition(header), headerDate);
            };
            panel.Children.Add(header);

            foreach (var occurrence in list)
            {
                panel.Children.Add(BuildAgendaRow(occurrence, date));
            }
        }

        if (panel.Children.Count == 0)
        {
            panel.Children.Add(new TextBlock { Text = "予定はありません", Opacity = 0.6 });
        }

        // 日付見出し以外の余白では、表示の起点の日に追加する。
        var scroll = new ScrollViewer
        {
            Content = panel,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = TransparentBrush,
        };
        scroll.RightTapped += (_, e) =>
        {
            if (!e.Handled)
            {
                ShowAddEventMenu(scroll, e.GetPosition(scroll), from);
            }
        };
        ViewHost.Children.Add(scroll);
    }

    private Border BuildAgendaRow(EventOccurrence occurrence, DateOnly date)
    {
        var row = new Grid { ColumnSpacing = 8, Padding = new Thickness(4, 3, 4, 3) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var bar = new Rectangle { Fill = EventBrush(occurrence), RadiusX = 2, RadiusY = 2 };
        Grid.SetColumn(bar, 0);
        row.Children.Add(bar);

        var time = new TextBlock
        {
            Text = ScheduleItem.FormatTime(occurrence),
            FontSize = 10.67,
            Opacity = 0.75,
            VerticalAlignment = VerticalAlignment.Center,
        };
        ApplyEventFont(time);
        Grid.SetColumn(time, 1);
        row.Children.Add(time);

        var summary = new TextBlock
        {
            Text = occurrence.Summary,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        ApplyEventFont(summary);
        Grid.SetColumn(summary, 2);
        row.Children.Add(summary);

        if (AlarmText(occurrence) is { Length: > 0 } alarmText)
        {
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var bell = new FontIcon { Glyph = ScheduleItem.BellGlyph, FontSize = 11, Opacity = 0.75 };
            ToolTipService.SetToolTip(bell, $"通知: {alarmText}");
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(bell, $"通知: {alarmText}");
            Grid.SetColumn(bell, 3);
            row.Children.Add(bell);
        }

        var host = new Border { Child = row, CornerRadius = new CornerRadius(3) };
        AttachEventInteraction(host, occurrence, date);
        return host;
    }

    // -------------------------------------------------------- 右ペイン・状態

    private void UpdateSchedulePane()
    {
        ScheduleTitle.Text = $"{_selected:yyyy年M月d日} ({"日月火水木金土"[(int)_selected.DayOfWeek]})";

        var holidays = LoadHolidays(_selected, _selected.AddDays(1));
        var occurrences = LoadOccurrences(_selected, _selected.AddDays(1)).GetValueOrDefault(_selected)
                          ?? new List<EventOccurrence>();

        _scheduleItems.Clear();
        foreach (var occurrence in occurrences)
        {
            var source = _service.FindSource(occurrence.SourceId);
            _scheduleItems.Add(new ScheduleItem
            {
                Occurrence = occurrence,
                TimeText = ScheduleItem.FormatTime(occurrence),
                ColorBrush = EventBrush(occurrence),
                AlarmText = AlarmText(occurrence),
            });
        }

        var holidayName = holidays.GetValueOrDefault(_selected);
        ScheduleSubtitle.Text = occurrences.Count == 0
            ? (holidayName is null ? "予定はありません" : $"{holidayName} · 予定はありません")
            : (holidayName is null
                ? $"{occurrences.Count} 件の予定 · 右クリックでメニュー"
                : $"{holidayName} · {occurrences.Count} 件の予定");
    }

    /// <summary>予定に付いている通知の説明。鳴らない（通知が無い・全体をオフにしている）なら空。</summary>
    private string AlarmText(EventOccurrence occurrence) => _service.NotificationsEnabled
        ? string.Join("、", _service.EffectiveAlarms(occurrence.Event).Select(a => a.Describe(occurrence.IsAllDay)))
        : string.Empty;

    private void UpdateStatus()
    {
        var sources = _service.Sources;
        var subscribed = sources.Count(s => s.IsVisible);
        StatusText.Text = sources.Count == 0
            ? "カレンダー未登録 — 設定から ICS ファイルを購読してください"
            : $"● 購読中 {subscribed}/{sources.Count} カレンダー";

        var latest = _service.Store.Snapshots.Values
            .Select(s => s.LoadedAt)
            .DefaultIfEmpty(default)
            .Max();
        if (latest != default)
        {
            StatusText.Text += $"　最終更新 {latest:HH:mm:ss}";
        }

        CountText.Text = $"予定 {_service.Store.EventCount} 件";
    }

    // ------------------------------------------------------ コンテキストメニュー

    private void OnScheduleItemRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ScheduleItem item })
        {
            ScheduleList.SelectedItem = item;
        }

        // 一覧の余白用の「予定を追加」メニューまで開かないようにする。
        e.Handled = true;
    }

    private async void OnScheduleItemDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ScheduleItem item })
        {
            e.Handled = true;
            await EditEventAsync(item.Occurrence);
        }
    }

    private async void OnEditScheduleClick(object sender, RoutedEventArgs e)
    {
        var item = (sender as FrameworkElement)?.DataContext as ScheduleItem
                   ?? ScheduleList.SelectedItem as ScheduleItem;
        if (item is not null)
        {
            await EditEventAsync(item.Occurrence);
        }
    }

    /// <summary>右ペインの余白の右クリック。選択中の日に予定を追加する。</summary>
    private void OnScheduleListRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (!e.Handled)
        {
            e.Handled = true;
            ShowAddEventMenu(ScheduleList, e.GetPosition(ScheduleList), _selected);
        }
    }

    private async void OnAddEventClick(object sender, RoutedEventArgs e) => await AddEventAsync(_selected);

    // ------------------------------------------------------ 予定の追加・修正

    /// <summary>空き領域の右クリックメニュー。月・週・日・一覧・右ペインで共通に使う。</summary>
    private void ShowAddEventMenu(
        UIElement target, Windows.Foundation.Point position, DateOnly date, int? hour = null, bool allDay = false)
    {
        var add = new MenuFlyoutItem { Text = "予定を追加", Icon = new FontIcon { Glyph = "" } };
        add.Click += async (_, _) => await AddEventAsync(date, hour, allDay);
        var flyout = new MenuFlyout();
        flyout.Items.Add(add);
        flyout.ShowAt(target, new FlyoutShowOptions { Position = position });
    }

    /// <summary>
    /// 予定を追加する。追加先の既定は、表示中で祝日以外の最初のカレンダー
    /// （無ければ最初のカレンダー）。ダイアログで変更できる。
    /// </summary>
    private async Task AddEventAsync(DateOnly date, int? hour = null, bool allDay = false)
    {
        var sources = _service.Sources;
        if (sources.Count == 0)
        {
            await ShowMessageAsync("予定を追加できません", "先に設定画面でカレンダーを追加してください。");
            return;
        }

        var target = sources.FirstOrDefault(s => s.IsVisible && !s.IsHolidayCalendar)
                     ?? sources.FirstOrDefault(s => s.IsVisible)
                     ?? sources[0];
        await SaveFromEditorAsync(EventDraft.ForNew(
            target.Id, date, DateTime.Now, hour, allDay, _service.AlarmDefaults));
    }

    private async Task EditEventAsync(EventOccurrence occurrence)
    {
        SelectOccurrence(occurrence);
        await SaveFromEditorAsync(EventDraft.FromEvent(
            occurrence.Event, _service.Store.TimeZones,
            _service.EffectiveAlarms(occurrence.Event), _service.AlarmDefaults));
    }

    private async Task SaveFromEditorAsync(EventDraft draft)
    {
        var result = await EventEditorDialog.ShowAsync(
            RootGrid.XamlRoot, draft, _service.Sources, _service.NotificationsEnabled);
        if (result is null)
        {
            return;
        }

        try
        {
            var saved = await _service.SaveEventAsync(result);
            _selected = DateOnly.FromDateTime(_service.Store.TimeZones.ToLocal(saved.Start).DateTime);
            Render();
        }
        catch (Exception ex)
        {
            await ShowMessageAsync("予定を保存できませんでした", ex.Message);
        }
    }

    private async void OnDeleteScheduleClick(object sender, RoutedEventArgs e)
    {
        var item = (sender as FrameworkElement)?.DataContext as ScheduleItem
                   ?? ScheduleList.SelectedItem as ScheduleItem;
        if (item is not null)
        {
            await DeleteEventAsync(item.SourceId, item.Uid, item.Summary);
        }
    }

    /// <summary>予定を削除する。右ペインとビュー上の右クリックメニューで共通に使う。</summary>
    private async Task DeleteEventAsync(string sourceId, string uid, string summary)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = RootGrid.XamlRoot,
            Title = "予定を削除",
            Content = $"「{summary}」を削除します。よろしいですか？",
            PrimaryButtonText = "削除",
            CloseButtonText = "キャンセル",
            DefaultButton = ContentDialogButton.Close,
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        try
        {
            await _service.DeleteEventAsync(sourceId, uid);
            _selectedEventKey = null;
            Render();
        }
        catch (Exception ex)
        {
            await ShowMessageAsync("削除に失敗しました", ex.Message);
        }
    }

    private async Task ShowMessageAsync(string title, string message)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = RootGrid.XamlRoot,
            Title = title,
            Content = message,
            CloseButtonText = "OK",
        };
        await dialog.ShowAsync();
    }

    // ------------------------------------------------------------ 予定の選択

    /// <summary>予定 1 件を識別するキー。同じ UID でも繰り返しの各回を区別する。</summary>
    private static string EventKey(EventOccurrence occurrence) =>
        $"{occurrence.SourceId}{occurrence.Uid}{occurrence.Start:O}";

    private static string DisplayName(EventOccurrence occurrence) =>
        string.IsNullOrWhiteSpace(occurrence.Summary) ? "(タイトルなし)" : occurrence.Summary;

    /// <summary>
    /// ビュー上の予定を選択・右クリック削除できるようにする。
    /// 月・週・日・一覧のどのビューでも同じ操作になるよう、描画側から共通に呼ぶ。
    /// </summary>
    private void AttachEventInteraction(Border element, EventOccurrence occurrence, DateOnly date)
    {
        // 選択枠の分だけ大きさが変わらないよう、太さは常に確保して色だけ切り替える。
        element.BorderThickness = new Thickness(ChipBorder);
        element.BorderBrush = TransparentBrush;

        var flyout = new MenuFlyout();
        var edit = new MenuFlyoutItem { Text = "修正", Icon = new FontIcon { Glyph = "" } };
        edit.Click += async (_, _) => await EditEventAsync(occurrence);
        flyout.Items.Add(edit);
        var delete = new MenuFlyoutItem { Text = "削除", Icon = new FontIcon { Glyph = "" } };
        delete.Click += async (_, _) =>
            await DeleteEventAsync(occurrence.SourceId, occurrence.Uid, DisplayName(occurrence));
        flyout.Items.Add(delete);
        element.ContextFlyout = flyout;

        element.Tapped += (_, e) =>
        {
            SelectDate(date);
            SelectOccurrence(occurrence);
            // セル側の Tapped まで伝わると、予定ではなく日付だけを選んだ扱いになる。
            e.Handled = true;
        };
        element.DoubleTapped += async (_, e) =>
        {
            // セル側の「ダブルクリックで追加」まで伝わらないようにする。
            e.Handled = true;
            await EditEventAsync(occurrence);
        };
        element.RightTapped += (_, e) =>
        {
            SelectDate(date);
            SelectOccurrence(occurrence);
            // セルや時間帯の「予定を追加」メニューまで開かないようにする。
            e.Handled = true;
        };

        var key = EventKey(occurrence);
        _eventElements.Add((key, element));
        if (_selectedEventKey == key)
        {
            ApplyEventSelection(element, true);
        }
    }

    private void ApplyEventSelection(Border element, bool selected) =>
        element.BorderBrush = selected
            ? (Brush)Application.Current.Resources["TextFillColorPrimaryBrush"]
            : TransparentBrush;

    /// <summary>予定の選択。描き直さず、枠の色だけを付け替える。</summary>
    private void SelectOccurrence(EventOccurrence occurrence)
    {
        var key = EventKey(occurrence);
        if (_selectedEventKey == key)
        {
            return;
        }

        _selectedEventKey = key;
        foreach (var (elementKey, element) in _eventElements)
        {
            ApplyEventSelection(element, elementKey == key);
        }

        // 右ペインの一覧も同じ予定に合わせる。
        var item = _scheduleItems.FirstOrDefault(i => EventKey(i.Occurrence) == key);
        if (item is not null)
        {
            ScheduleList.SelectedItem = item;
        }
    }

    // ------------------------------------------------------------ キーボード

    /// <summary>
    /// 月表示の選択日を矢印キーで動かす。
    /// 右ペインの一覧にフォーカスがあるときは、一覧の項目移動を優先する。
    /// </summary>
    private void OnRootPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_viewMode != CalendarViewMode.Month)
        {
            return;
        }

        var days = e.Key switch
        {
            VirtualKey.Left => -1,
            VirtualKey.Right => 1,
            VirtualKey.Up => -7,
            VirtualKey.Down => 7,
            _ => 0,
        };

        if (days == 0 || IsFocusInsideSchedulePane())
        {
            return;
        }

        MoveSelection(days);
        e.Handled = true;
    }

    private bool IsFocusInsideSchedulePane()
    {
        if (FocusManager.GetFocusedElement(RootGrid.XamlRoot) is not DependencyObject focused)
        {
            return false;
        }

        for (var node = focused; node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (ReferenceEquals(node, ScheduleList))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>選択日を動かす。月をまたぐ場合は表示中の月も切り替える。</summary>
    private void MoveSelection(int days)
    {
        DateOnly target;
        try
        {
            target = _selected.AddDays(days);
        }
        catch (ArgumentOutOfRangeException)
        {
            // DateOnly の範囲外。何もしない。
            return;
        }

        if (target.Year != _anchor.Year || target.Month != _anchor.Month)
        {
            _anchor = target;
            _selected = target;
            Render();
            return;
        }

        SelectDate(target);
    }

    // ------------------------------------------------------- 表示要素・フォント

    /// <summary>カラーテーマ・右ペイン・ステータスバー・フォントを設定に合わせる。</summary>
    private void ApplyChrome()
    {
        _preset = _service.ColorPreset;
        // 予定の色の候補もカラーテーマに合わせる。既存カレンダーの色は変えない。
        ColorOption.SetPalette(_preset.Palette);
        SidePaneSplitter.HighlightBrush = AccentBrush();

        ApplySidePaneVisibility(_service.ShowSidePane);
        StatusBar.Visibility = _service.ShowStatusBar ? Visibility.Visible : Visibility.Collapsed;
        ApplyFonts();
    }

    private void ApplySidePaneVisibility(bool visible)
    {
        SidePaneToggle.IsChecked = visible;
        SidePane.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        SidePaneSplitter.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

        // ColumnDefinition.MinWidth は Width より優先される。先に 0 へ戻さないと、
        // 非表示にしても列が MinWidth ぶん残り、カレンダーが右端まで広がらない。
        SidePaneColumn.MinWidth = visible ? SidePaneSplitter.MinTargetWidth : 0;
        SidePaneColumn.Width = visible
            ? new GridLength(Math.Clamp(
                _service.SidePaneWidth, SidePaneSplitter.MinTargetWidth, SidePaneSplitter.MaxTargetWidth))
            : new GridLength(0);
    }

    private void OnToggleSidePaneClick(object sender, RoutedEventArgs e)
    {
        var visible = SidePaneToggle.IsChecked == true;
        _service.ShowSidePane = visible;
        ApplySidePaneVisibility(visible);
    }

    /// <summary>
    /// フォントを設定に合わせる。UI フォントの大半は <see cref="App.ApplyUiFont"/> の
    /// 暗黙スタイルで効くが、XAML に直接書いた要素は個別に指定しないと切り替わらない。
    /// </summary>
    private void ApplyFonts()
    {
        var ui = _service.UiFontFamily;
        if (!string.IsNullOrEmpty(ui))
        {
            var uiFont = new FontFamily(ui);
            foreach (var text in new[] { PeriodTitle, ScheduleTitle, ScheduleSubtitle, StatusText, ErrorText, CountText })
            {
                text.FontFamily = uiFont;
            }
        }

        var events = _service.EventFontFamily;
        _eventFont = string.IsNullOrEmpty(events) ? null : new FontFamily(events);
        if (_eventFont is not null)
        {
            ScheduleList.FontFamily = _eventFont;
        }

        // フォントが変わると月表示の各要素の高さも変わるため、収まる本数の基準を測り直す。
        MeasureMonthMetrics();
        _monthCapacity = -1;
    }

    /// <summary>
    /// UI フォントを個別に指定する。暗黙スタイルはツリーに載った要素にしか効かないため、
    /// 計測用に作った要素などにはこちらで明示する。
    /// </summary>
    private void ApplyUiFont(TextBlock text)
    {
        var ui = _service.UiFontFamily;
        if (!string.IsNullOrEmpty(ui))
        {
            text.FontFamily = new FontFamily(ui);
        }
    }

    private void ApplyEventFont(TextBlock text)
    {
        if (_eventFont is not null)
        {
            text.FontFamily = _eventFont;
        }
    }

    // ---------------------------------------------------------------- 見た目

    /// <summary>
    /// 週・日表示の罫線。CardStrokeColorDefaultBrush はダークテーマでほぼ黒く、
    /// 背景と見分けがつかないため、カラーテーマが持つ罫線色を直接指定する。
    /// </summary>
    private Brush GridLineBrush() =>
        new SolidColorBrush(ParseColor(_preset.ResolveGridLine(RootGrid.ActualTheme == ElementTheme.Dark)));

    private Color SundayColor => ParseColor(_preset.Sunday);

    /// <summary>今日のマーカーや選択枠に使う強調色。プリセット未指定ならシステムのアクセント。</summary>
    private Brush AccentBrush() => _preset.Accent is null
        ? (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"]
        : new SolidColorBrush(ParseColor(_preset.Accent));

    private Brush WeekdayBrush(int dayOfWeek, bool isHoliday)
    {
        if (isHoliday || dayOfWeek == 0)
        {
            return new SolidColorBrush(SundayColor);
        }

        if (dayOfWeek == 6)
        {
            return new SolidColorBrush(ParseColor(_preset.Saturday));
        }

        return (Brush)Application.Current.Resources["TextFillColorPrimaryBrush"];
    }

    /// <summary>
    /// 予定の表示色。キーワード・カテゴリの規則が一致すればその色、
    /// なければカレンダーの色を使う。
    /// </summary>
    private Color EventColor(EventOccurrence occurrence)
    {
        var calendarColor = _service.FindSource(occurrence.SourceId)?.ColorHex ?? "#0067C0";
        return ParseColor(_colors.Resolve(occurrence, calendarColor));
    }

    private Brush EventBrush(EventOccurrence occurrence) => new SolidColorBrush(EventColor(occurrence));

    /// <summary>
    /// 背景色の上に置く文字色。淡い色（パステル）も選べるようにしたため、
    /// 白固定ではなく明度から白／黒を選ぶ。
    /// </summary>
    internal static Color ContrastText(Color background)
    {
        // ITU-R BT.601 の輝度。0.5 を境に白黒を切り替える。
        var luminance = ((0.299 * background.R) + (0.587 * background.G) + (0.114 * background.B)) / 255.0;
        return luminance > 0.6 ? Color.FromArgb(255, 22, 22, 22) : Microsoft.UI.Colors.White;
    }

    private static Brush ContrastBrush(Color background) => new SolidColorBrush(ContrastText(background));

    internal static Color ParseColor(string hex)
    {
        var text = hex.TrimStart('#');
        try
        {
            if (text.Length == 6)
            {
                return Color.FromArgb(
                    255,
                    Convert.ToByte(text.Substring(0, 2), 16),
                    Convert.ToByte(text.Substring(2, 2), 16),
                    Convert.ToByte(text.Substring(4, 2), 16));
            }

            if (text.Length == 8)
            {
                return Color.FromArgb(
                    Convert.ToByte(text.Substring(0, 2), 16),
                    Convert.ToByte(text.Substring(2, 2), 16),
                    Convert.ToByte(text.Substring(4, 2), 16),
                    Convert.ToByte(text.Substring(6, 2), 16));
            }
        }
        catch (Exception e) when (e is FormatException or OverflowException or ArgumentException)
        {
            // 既定色にフォールバックする。
        }

        return Color.FromArgb(255, 0, 103, 192);
    }

    /// <summary>設定画面から表示を更新するためのフック。色分け規則・表示要素も読み直す。</summary>
    public void RefreshFromSettings() => DispatcherQueue.TryEnqueue(() =>
    {
        _colors = _service.CreateColorResolver();
        ApplyChrome();
        // カラーテーマを変えると明暗が変わりうるため、テーマも当て直す。
        ApplyTheme(_service.Theme);
        ApplyTitleBarMode();
        Render();
    });

    /// <summary>
    /// ウィンドウの高さが変わるとセルに収まる件数も変わる。
    /// 件数が変化したときだけ描き直し、リサイズ中の毎フレーム再構築を避ける。
    /// </summary>
    private void OnViewHostSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_viewMode != CalendarViewMode.Month)
        {
            return;
        }

        if (MonthCellChipCapacity() != _monthCapacity)
        {
            Render();
        }
    }
}
