using System.Runtime.InteropServices;
using Calendar.Core.Models;
using Calendar.Core.Services;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.UI;

namespace Calendar.App;

/// <summary>
/// 通知領域のアイコンから開くミニカレンダー（月表示のみ・右ペインなし）。
///
/// 常駐中のメモリを抑えるため、開くたびに作り、フォーカスを失ったら閉じて破棄する。
/// 予定を載せるのは今月だけで、ほかの月へ切り替えたら祝日だけを載せる（<see cref="MiniCalendarMonth"/>）。
/// </summary>
internal sealed partial class MiniCalendarWindow : Window
{
    /// <summary>ウィンドウの幅と、月表示の部分（見出し・曜日・日付のグリッド）の高さ（論理ピクセル）。</summary>
    public const int LogicalWidth = 500;
    public const int MonthLogicalHeight = 600;

    // セルに載せる件数をセルの高さから求めるため、セル内の要素の高さは固定にする。
    private const double DayNumberHeight = 16;
    private const double LineHeight = 14;
    private const double LineSpacing = 1;
    private const double CellChrome = 5;            // 余白 2 × 2 + 枠線 0.5 × 2
    private const double WeekdayHeaderHeight = 20;  // 曜日 16 + 下余白 4

    // 月表示の下の「今日の予定」一覧。
    private const double RootRowSpacing = 6;
    private const double TodayTitleHeight = 24;
    private const double TodayRowHeight = 22;

    /// <summary>ウィンドウの余白（上下）とヘッダーの高さ。セルの高さを初めに見積もるのに使う。</summary>
    private const double RootPadding = 10;
    private const double HeaderHeight = 30;

    private static readonly SolidColorBrush TransparentBrush = new(Color.FromArgb(0, 0, 0, 0));

    private readonly CalendarService _service;
    private readonly ColorPreset _preset;
    private readonly EventColorResolver _colors;
    private readonly Grid _root = new() { Padding = new Thickness(RootPadding), RowSpacing = RootRowSpacing };
    private readonly TextBlock _title = new()
    {
        FontSize = 16,
        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(6, 0, 6, 0),
    };
    private readonly Grid _monthHost = new();
    private readonly StackPanel _todayHost = new();
    private int _monthOffset;
    private bool _closing;

    /// <summary>セルに載せる行数（祝日の行を含む）と、それを求めたときの週数。</summary>
    private int _capacity;
    private int _weeks;

    /// <summary>今日の予定。開いている間は変わらないため、最初に読んだものを使う。</summary>
    private IReadOnlyList<EventOccurrence> _todayEvents = Array.Empty<EventOccurrence>();
    private string? _todayHoliday;

    public MiniCalendarWindow(CalendarService service)
    {
        _service = service;
        _preset = service.ColorPreset;
        _colors = service.CreateColorResolver();
        Title = "Calendar";

        _root.RequestedTheme = _preset.Base switch
        {
            PresetBase.Light => ElementTheme.Light,
            PresetBase.Dark => ElementTheme.Dark,
            _ => service.Theme switch
            {
                AppTheme.Light => ElementTheme.Light,
                AppTheme.Dark => ElementTheme.Dark,
                _ => ElementTheme.Default,
            },
        };
        // 明暗を決めてから取る（背景もその明暗の色にするため）。
        _root.Background = App.ThemeBrush(_root, ThemeColor.Background, _preset);
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.Children.Add(BuildHeader());
        Grid.SetRow(_monthHost, 1);
        _root.Children.Add(_monthHost);
        Grid.SetRow(_todayHost, 2);
        _root.Children.Add(_todayHost);

        // セルの実際の高さで載せる件数を決め直す（初回は見積もりで描く）。
        _monthHost.SizeChanged += (_, e) =>
        {
            var capacity = CellCapacity(e.NewSize.Height, _weeks);
            if (_weeks > 0 && capacity != _capacity)
            {
                _capacity = capacity;
                Render();
            }
        };
        _root.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Escape)
            {
                CloseOnce();
            }
        };
        // 開いている間に Windows の明暗が変わったら、コードで決めた背景と日付の色も取り直す。
        _root.ActualThemeChanged += (_, _) =>
        {
            _root.Background = App.ThemeBrush(_root, ThemeColor.Background, _preset);
            Render();
        };
        Content = _root;

        ConfigureWindow();
        Activated += (_, e) =>
        {
            // 外をクリックしたら閉じる（通知領域のフライアウトと同じふるまい）。
            if (e.WindowActivationState == WindowActivationState.Deactivated)
            {
                CloseOnce();
            }
        };
        Closed += (_, _) => _closing = true;

        Render();
    }

    /// <summary>メインウィンドウを開くボタンが押された。</summary>
    public event Action? OpenMainRequested;

    /// <summary>
    /// 通知領域のフライアウトと同じく、作業領域の右下に寄せて表示する（<see cref="MiniCalendarPlacement"/>）。
    /// アイコンが隠れたインジケーターから押された場合は、その一覧に隠れない位置へずらす。
    /// </summary>
    /// <param name="anchorX">押されたアイコンの位置（画面座標・物理ピクセル）。表示するモニターの判定に使う。</param>
    /// <param name="anchorY">押されたアイコンの位置（画面座標・物理ピクセル）。</param>
    public void ShowAt(int anchorX, int anchorY)
    {
        var appWindow = AppWindow;
        var scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
        if (scale <= 0)
        {
            scale = 1;
        }

        var work = DisplayArea.GetFromPoint(new PointInt32(anchorX, anchorY), DisplayAreaFallback.Nearest).WorkArea;
        // Windows 11 のフライアウトと同じく、作業領域の端から 12px（論理）空ける。
        const double marginLogical = 12;
        var margin = (int)Math.Round(marginLogical * scale);

        // 今日の予定の一覧は件数に応じて伸ばし、ウィンドウが作業領域に収まる高さを上限にする。
        var maxWindowHeight = (work.Height / scale) - (2 * marginLogical);
        var layout = MiniCalendarLayout.TodayList(
            _todayEvents.Count, TodayRowHeight, RootRowSpacing + TodayTitleHeight, maxWindowHeight - MonthLogicalHeight);
        BuildTodayList(layout);

        var width = (int)Math.Round(LogicalWidth * scale);
        var height = (int)Math.Round((MonthLogicalHeight + layout.Height) * scale);

        var avoid = TrayIcon.FindOverflowArea(anchorX, anchorY, scale, work.Y + work.Height);
        var placed = MiniCalendarPlacement.Compute(
            new PixelRect(work.X, work.Y, work.Width, work.Height), width, height, margin, avoid);
        appWindow.MoveAndResize(new RectInt32(placed.X, placed.Y, placed.Width, placed.Height));
        Activate();
        SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
    }

    private void ConfigureWindow()
    {
        var presenter = OverlappedPresenter.Create();
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        presenter.IsAlwaysOnTop = true;
        presenter.SetBorderAndTitleBar(true, false);
        AppWindow.SetPresenter(presenter);
        // Alt+Tab やタスクバーには出さない（通知領域から開く補助ウィンドウのため）。
        AppWindow.IsShownInSwitchers = false;
        MainWindow.ApplyWindowIcon(AppWindow);
    }

    private void CloseOnce()
    {
        if (_closing)
        {
            return;
        }

        _closing = true;
        Close();
    }

    /// <summary>
    /// ヘッダー: 左に年月、右に [前の月] [今月] [次の月] [メインウィンドウを開く]。
    /// 月を移る操作を「今月」の左右にまとめ、年月の文字幅で矢印の位置が動かないようにする。
    /// </summary>
    private Grid BuildHeader()
    {
        var header = new Grid { ColumnSpacing = 4 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var previous = GlyphButton("", "前の月", () => Move(-1));
        var next = GlyphButton("", "次の月", () => Move(1));
        var today = new Button { Content = "今月", Height = 30, Padding = new Thickness(8, 0, 8, 0) };
        today.Click += (_, _) => Move(-_monthOffset);
        var openMain = GlyphButton("", "メインウィンドウを開く", () =>
        {
            OpenMainRequested?.Invoke();
            CloseOnce();
        });

        Grid.SetColumn(_title, 0);
        Grid.SetColumn(previous, 1);
        Grid.SetColumn(today, 2);
        Grid.SetColumn(next, 3);
        Grid.SetColumn(openMain, 4);
        header.Children.Add(_title);
        header.Children.Add(previous);
        header.Children.Add(today);
        header.Children.Add(next);
        header.Children.Add(openMain);
        return header;
    }

    private static Button GlyphButton(string glyph, string tooltip, Action onClick)
    {
        var button = new Button
        {
            Content = new FontIcon { Glyph = glyph, FontSize = 12 },
            Width = 34,
            Height = 30,
            Padding = new Thickness(0),
        };
        ToolTipService.SetToolTip(button, tooltip);
        button.Click += (_, _) => onClick();
        return button;
    }

    private void Move(int delta)
    {
        if (delta == 0)
        {
            return;
        }

        _monthOffset += delta;
        Render();
    }

    private void Render()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var month = MiniCalendarMonth.Build(_service, today, _monthOffset);
        _title.Text = $"{month.Month:yyyy年M月}";
        if (_weeks == 0)
        {
            _todayEvents = month.TodayEvents;
            _todayHoliday = month.TodayHoliday;
        }

        // 週数が変わる（5 週 ⇔ 6 週）とセルの高さも変わる。実際の高さが出る前は見積もりで求める。
        if (month.Weeks != _weeks)
        {
            _weeks = month.Weeks;
            var gridHeight = _monthHost.ActualHeight > 0
                ? _monthHost.ActualHeight
                : MonthLogicalHeight - (2 * RootPadding) - HeaderHeight - RootRowSpacing;
            _capacity = CellCapacity(gridHeight, _weeks);
        }

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var w = 0; w < month.Weeks; w++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        }

        for (var c = 0; c < 7; c++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var header = new TextBlock
            {
                Text = "日月火水木金土"[c].ToString(),
                FontSize = 11,
                Height = WeekdayHeaderHeight - 4,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 4),
                Foreground = WeekdayBrush(c, false),
            };
            Grid.SetColumn(header, c);
            grid.Children.Add(header);
        }

        for (var i = 0; i < month.Weeks * 7; i++)
        {
            var date = month.GridStart.AddDays(i);
            var cell = BuildCell(date, month, today, _capacity);
            Grid.SetRow(cell, (i / 7) + 1);
            Grid.SetColumn(cell, i % 7);
            grid.Children.Add(cell);
        }

        _monthHost.Children.Clear();
        _monthHost.Children.Add(grid);
    }

    private Border BuildCell(DateOnly date, MiniCalendarMonth month, DateOnly today, int capacity)
    {
        var holiday = month.Holidays.GetValueOrDefault(date);
        var inMonth = date.Month == month.Month.Month && date.Year == month.Month.Year;
        var panel = new StackPanel { Spacing = LineSpacing };

        var day = new TextBlock
        {
            Text = date.Day.ToString(),
            FontSize = 11,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = WeekdayBrush((int)date.DayOfWeek, holiday is not null),
            Opacity = inMonth ? 1.0 : 0.4,
        };
        var dayHost = new Border
        {
            Child = day,
            Height = DayNumberHeight,
            Padding = new Thickness(4, 0, 4, 0),
            CornerRadius = new CornerRadius(8),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        if (date == today && AccentBrush() is SolidColorBrush accent)
        {
            dayHost.Background = accent;
            day.Foreground = new SolidColorBrush(MainWindow.ContrastText(accent.Color));
        }

        panel.Children.Add(dayHost);

        var tooltip = new List<string>();
        if (holiday is not null)
        {
            panel.Children.Add(Line(holiday, new SolidColorBrush(ParseOr(_preset.Sunday)), null));
            tooltip.Add(holiday);
        }

        // 祝日の行もセルの行数に含める。
        var events = month.Events.GetValueOrDefault(date) ?? Array.Empty<EventOccurrence>();
        var shown = MonthCellLayout.Shown(events.Count, Math.Max(1, capacity - (holiday is null ? 0 : 1)));
        foreach (var occurrence in events.Take(shown))
        {
            var color = EventColor(occurrence);
            panel.Children.Add(Line(occurrence.Summary, new SolidColorBrush(MainWindow.ContrastText(color)),
                new SolidColorBrush(color)));
        }

        if (events.Count > shown)
        {
            panel.Children.Add(new TextBlock
            {
                Text = $"他 {events.Count - shown} 件",
                FontSize = 9,
                Height = LineHeight,
                Opacity = 0.6,
            });
        }

        tooltip.AddRange(events.Select(o => $"{ScheduleItem.FormatTime(o)}  {o.Summary}"));

        var border = new Border
        {
            Child = panel,
            Padding = new Thickness(2),
            BorderThickness = new Thickness(0.5),
            BorderBrush = App.ThemeBrush(_root, ThemeColor.Stroke, _preset),
            Background = holiday is not null
                ? new SolidColorBrush(Color.FromArgb(20, ParseOr(_preset.Sunday).R, ParseOr(_preset.Sunday).G,
                    ParseOr(_preset.Sunday).B))
                : TransparentBrush,
        };
        if (tooltip.Count > 0)
        {
            ToolTipService.SetToolTip(border, string.Join(Environment.NewLine, tooltip));
        }

        return border;
    }

    /// <summary>セルに載せる行数（祝日の行を含む）。月表示の部分の高さと週数から求める。</summary>
    private static int CellCapacity(double gridHeight, int weeks) => weeks <= 0
        ? MonthCellLayout.MinCapacity
        : MonthCellLayout.Capacity(
            (gridHeight - WeekdayHeaderHeight) / weeks, CellChrome, DayNumberHeight + LineSpacing, LineHeight + LineSpacing);

    /// <summary>
    /// 月表示の下に今日の予定を並べる。高さは <see cref="MiniCalendarLayout.TodayList"/> が決め、
    /// 入りきらない分は「他 N 件」の 1 行にまとめる（ツールチップで残りを確認できる）。
    /// </summary>
    private void BuildTodayList(TodayListLayout layout)
    {
        _todayHost.Children.Clear();
        _todayHost.Height = layout.Height - RootRowSpacing;

        var today = DateTime.Today;
        var title = $"今日の予定  {today:M月d日}（{"日月火水木金土"[(int)today.DayOfWeek]}）";
        _todayHost.Children.Add(new TextBlock
        {
            Text = _todayHoliday is null ? title : $"{title}  {_todayHoliday}",
            FontSize = 12,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Height = TodayTitleHeight,
            Padding = new Thickness(2, 4, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
        });

        if (_todayEvents.Count == 0)
        {
            _todayHost.Children.Add(TodayRow(null, "予定はありません", string.Empty, 0.6));
            return;
        }

        foreach (var occurrence in _todayEvents.Take(layout.Shown))
        {
            _todayHost.Children.Add(TodayRow(new SolidColorBrush(EventColor(occurrence)),
                ScheduleItem.FormatTime(occurrence), occurrence.Summary, 1.0));
        }

        if (layout.Overflow > 0)
        {
            var more = TodayRow(null, $"他 {layout.Overflow} 件", string.Empty, 0.6);
            ToolTipService.SetToolTip(more, string.Join(Environment.NewLine,
                _todayEvents.Skip(layout.Shown).Select(o => $"{ScheduleItem.FormatTime(o)}  {o.Summary}")));
            _todayHost.Children.Add(more);
        }
    }

    private static Grid TodayRow(Brush? bar, string time, string summary, double opacity)
    {
        var row = new Grid { Height = TodayRowHeight, ColumnSpacing = 8, Opacity = opacity };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        if (bar is not null)
        {
            var mark = new Microsoft.UI.Xaml.Shapes.Rectangle { Fill = bar, RadiusX = 2, RadiusY = 2, Margin = new Thickness(0, 3, 0, 3) };
            row.Children.Add(mark);
        }

        var timeText = new TextBlock { Text = time, FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(timeText, 1);
        Grid.SetColumnSpan(timeText, summary.Length == 0 ? 2 : 1);
        row.Children.Add(timeText);

        var summaryText = new TextBlock
        {
            Text = summary,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(summaryText, 2);
        row.Children.Add(summaryText);
        return row;
    }

    private static Border Line(string text, Brush foreground, Brush? background) => new()
    {
        Height = LineHeight,
        Background = background,
        CornerRadius = new CornerRadius(2),
        Padding = new Thickness(2, 0, 2, 0),
        Child = new TextBlock
        {
            Text = text,
            FontSize = 9,
            Foreground = foreground,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap,
        },
    };

    private Color EventColor(EventOccurrence occurrence)
    {
        var calendarColor = _service.FindSource(occurrence.SourceId)?.ColorHex ?? "#0067C0";
        return MainWindow.ParseColor(_colors.Resolve(occurrence, calendarColor));
    }

    private Brush WeekdayBrush(int dayOfWeek, bool isHoliday)
    {
        if (isHoliday || dayOfWeek == 0)
        {
            return new SolidColorBrush(ParseOr(_preset.Sunday));
        }

        return dayOfWeek == 6
            ? new SolidColorBrush(ParseOr(_preset.Saturday))
            : App.ThemeBrush(_root, ThemeColor.Text, _preset);
    }

    private Brush AccentBrush() => App.ThemeBrush(_root, ThemeColor.Accent, _preset);

    private static Color ParseOr(string? hex) => MainWindow.ParseColor(hex ?? "#C42B1C");

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);
}
