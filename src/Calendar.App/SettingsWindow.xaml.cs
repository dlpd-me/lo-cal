using System.Collections.ObjectModel;
using System.ComponentModel;
using Calendar.Core.Models;
using Calendar.Core.Services;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Pickers;

namespace Calendar.App;

/// <summary>色選択プルダウンの 1 項目。</summary>
public sealed class ColorOption
{
    public required string Hex { get; init; }

    public required string Name { get; init; }

    public Brush Brush => new SolidColorBrush(MainWindow.ParseColor(Hex));

    /// <summary>
    /// 設定で選べる色。カレンダー・キーワード・カテゴリで共通に使う。
    /// 中身は選択中のカラーテーマのパレットで、テーマを変えると差し替わる。
    /// 文字色は背景の明度から白／黒を自動で選ぶため、淡色でも判読できる。
    /// </summary>
    public static IReadOnlyList<ColorOption> Palette { get; private set; } =
        Convert(ColorPresets.Default.Palette);

    /// <summary>カラーテーマの変更に合わせて候補を差し替える。</summary>
    public static void SetPalette(IReadOnlyList<PaletteColor> colors) => Palette = Convert(colors);

    private static IReadOnlyList<ColorOption> Convert(IReadOnlyList<PaletteColor> colors) =>
        colors.Select(c => new ColorOption { Hex = c.Hex, Name = c.Name }).ToArray();

    public static int IndexOf(string? hex)
    {
        for (var i = 0; i < Palette.Count; i++)
        {
            if (string.Equals(Palette[i].Hex, hex, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return 0;
    }

    public static bool IsInPalette(string? hex) =>
        Palette.Any(c => string.Equals(c.Hex, hex, StringComparison.OrdinalIgnoreCase));
}

/// <summary>設定画面のカレンダー行。</summary>
public sealed class CalendarRow
{
    public required CalendarSource Source { get; init; }

    public required CalendarService Service { get; init; }

    public string Name => Source.Name;

    public string UpdateModeText => !Source.HasSubscription
        ? "購読なし"
        : Source.UpdateMode switch
        {
            CalendarUpdateMode.Sync => "同期",
            CalendarUpdateMode.PeriodSync => "期間内同期",
            _ => "増分更新",
        };

    public string WatchPathText => Source.WatchPath ?? string.Empty;

    public Brush ColorBrush => new SolidColorBrush(MainWindow.ParseColor(Source.ColorHex));

    public bool IsVisible
    {
        get => Source.IsVisible;
        set => Service.SetVisibility(Source.Id, value);
    }
}

/// <summary>
/// 色を選ぶ編集行の共通部分。パレットからの選択に加えて、
/// カラーピッカーで指定した任意の色も候補の先頭に持てるようにする。
/// </summary>
public abstract partial class ColorRuleRow : INotifyPropertyChanged
{
    private int _colorIndex;

    protected ColorRuleRow(string? hex) => SetColor(hex);

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>この行の色の候補。任意の色を指定すると先頭に足す。</summary>
    public ObservableCollection<ColorOption> ColorOptions { get; } = new();

    public int ColorIndex
    {
        get => _colorIndex;
        set
        {
            // 行を作り直すと、使い回された ComboBox が候補の差し替えで -1 を書き戻す。
            var index = ListSelection.Accept(_colorIndex, value);
            if (_colorIndex == index)
            {
                return;
            }

            _colorIndex = index;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ColorIndex)));
        }
    }

    public string SelectedHex => ColorOptions.Count == 0
        ? ColorOption.Palette[0].Hex
        : ColorOptions[Math.Clamp(ColorIndex, 0, ColorOptions.Count - 1)].Hex;

    /// <summary>候補を作り直し、指定した色を選んだ状態にする。</summary>
    public void SetColor(string? hex)
    {
        ColorOptions.Clear();
        if (!string.IsNullOrWhiteSpace(hex) && !ColorOption.IsInPalette(hex))
        {
            ColorOptions.Add(new ColorOption { Hex = hex, Name = $"任意の色 {hex}" });
        }

        foreach (var option in ColorOption.Palette)
        {
            ColorOptions.Add(option);
        }

        var index = 0;
        for (var i = 0; i < ColorOptions.Count; i++)
        {
            if (string.Equals(ColorOptions[i].Hex, hex, StringComparison.OrdinalIgnoreCase))
            {
                index = i;
                break;
            }
        }

        // 候補の入れ替えで ComboBox の選択が外れているため、同じ位置でも必ず通知が飛ぶようにする。
        _colorIndex = -1;
        ColorIndex = index;
    }
}

/// <summary>キーワード色分けの編集行。</summary>
public sealed partial class KeywordRuleRow : ColorRuleRow
{
    private int _matchIndex;

    public KeywordRuleRow()
        : this(null)
    {
    }

    private KeywordRuleRow(string? hex)
        : base(hex)
    {
    }

    public string Keyword { get; set; } = string.Empty;

    public int MatchIndex
    {
        get => _matchIndex;
        set => _matchIndex = ListSelection.Accept(_matchIndex, value);
    }

    public IReadOnlyList<string> MatchOptions { get; } = new[] { "含む", "で始まる", "で終わる" };

    public static KeywordRuleRow From(KeywordColorRule rule) => new(rule.ColorHex)
    {
        Keyword = rule.Keyword,
        MatchIndex = rule.Match switch
        {
            KeywordMatch.StartsWith => 1,
            KeywordMatch.EndsWith => 2,
            _ => 0,
        },
    };

    public KeywordColorRule ToRule() => new()
    {
        Keyword = Keyword.Trim(),
        Match = MatchIndex switch
        {
            1 => KeywordMatch.StartsWith,
            2 => KeywordMatch.EndsWith,
            _ => KeywordMatch.Contains,
        },
        ColorHex = SelectedHex,
    };
}

/// <summary>カテゴリ色分けの編集行。</summary>
public sealed partial class CategoryRuleRow : ColorRuleRow
{
    public CategoryRuleRow()
        : this(null)
    {
    }

    private CategoryRuleRow(string? hex)
        : base(hex)
    {
    }

    public string Category { get; set; } = string.Empty;

    public static CategoryRuleRow From(CategoryColorRule rule) => new(rule.ColorHex)
    {
        Category = rule.Category,
    };

    public CategoryColorRule ToRule() => new()
    {
        Category = Category.Trim(),
        ColorHex = SelectedHex,
    };
}

public sealed partial class SettingsWindow : Window
{
    private readonly CalendarService _service;
    private readonly MainWindow _owner;
    private readonly ObservableCollection<CalendarRow> _calendars = new();
    private readonly ObservableCollection<KeywordRuleRow> _keywordRules = new();
    private readonly ObservableCollection<CategoryRuleRow> _categoryRules = new();

    /// <summary>カレンダー色の候補。パレットに無い色（任意指定）は先頭に足して選べるようにする。</summary>
    private readonly ObservableCollection<ColorOption> _calendarColorOptions = new();

    private bool _suppressThemeChange;

    /// <summary>外観（表示・フォント）の初期化中に変更イベントで保存しないためのフラグ。</summary>
    private bool _suppressAppearanceChange;

    public SettingsWindow(CalendarService service, MainWindow owner)
    {
        InitializeComponent();
        _service = service;
        _owner = owner;
        Title = "設定 — Calendar";

        CalendarListView.ItemsSource = _calendars;
        KeywordListView.ItemsSource = _keywordRules;
        CategoryListView.ItemsSource = _categoryRules;
        ColorBox.ItemsSource = _calendarColorOptions;

        ApplyTheme(_service.Theme);
        RootGrid.ActualThemeChanged += (_, _) => ApplyTitleBarTheme();

        _suppressThemeChange = true;
        ThemeSelector.SelectedIndex = _service.Theme switch
        {
            AppTheme.Light => 0,
            AppTheme.Dark => 1,
            _ => 2,
        };
        _suppressThemeChange = false;

        InitializeAppearance();
        InitializeNotifications();
        ReloadCalendars();
        ReloadColorRules();
        UpdateDetailState();
    }

    private CalendarSource? SelectedSource => (CalendarListView.SelectedItem as CalendarRow)?.Source;

    // ------------------------------------------------------------------ タブ

    /// <summary>
    /// 左ナビで選んだタブのページだけを表示する。ページは NavigationViewItem の Tag と
    /// 同じ名前の ScrollViewer で、操作結果の表示（<see cref="SettingsStatusText"/>）はタブの外に共通で置く。
    /// </summary>
    private void OnSettingsNavSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (PageHost is null || (args.SelectedItem as NavigationViewItem)?.Tag is not string page)
        {
            return;
        }

        foreach (var child in PageHost.Children.OfType<FrameworkElement>())
        {
            child.Visibility = child.Name == page ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    /// <summary>
    /// 左ナビが「≡」だけの表示（Minimal）になると、≡ ボタンがページの見出しに重なるため、
    /// そのときだけページを ≡ の高さぶん下げる。
    /// </summary>
    private void OnSettingsNavDisplayModeChanged(NavigationView sender, NavigationViewDisplayModeChangedEventArgs args)
    {
        PageHost.Margin = new Thickness(0, args.DisplayMode == NavigationViewDisplayMode.Minimal ? 36 : 0, 0, 0);
    }

    /// <summary>入力欄（キーワード・カテゴリ名）に最低限残す幅。これより狭くなる行は 2 段に折り返す。</summary>
    private const double RuleNameMinWidth = 160;

    /// <summary>
    /// 色分けの 1 行（入力欄 + 一致条件・色・ボタンのパネル）を、幅が足りなければ 2 段に折り返す。
    /// 1 段のままだと、狭いウィンドウで入力欄（*）が潰れて内容が読めなくなる。
    /// 折り返しても行の幅は変わらないので、切り替えで SizeChanged が往復することはない。
    /// </summary>
    private void OnRuleRowSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is not Grid row || row.Children.Count < 2
            || row.Children[0] is not FrameworkElement nameBox || row.Children[1] is not FrameworkElement controls)
        {
            return;
        }

        var narrow = e.NewSize.Width - controls.DesiredSize.Width - row.ColumnSpacing < RuleNameMinWidth;
        Grid.SetColumnSpan(nameBox, narrow ? 2 : 1);
        Grid.SetRow(controls, narrow ? 1 : 0);
        Grid.SetColumn(controls, narrow ? 0 : 1);
        Grid.SetColumnSpan(controls, narrow ? 2 : 1);
    }

    // ------------------------------------------------------------ 一覧の更新

    private void ReloadCalendars()
    {
        var selectedId = SelectedSource?.Id;
        _calendars.Clear();
        foreach (var source in _service.Sources)
        {
            _calendars.Add(new CalendarRow { Source = source, Service = _service });
        }

        if (selectedId is not null)
        {
            CalendarListView.SelectedItem = _calendars.FirstOrDefault(c => c.Source.Id == selectedId);
        }
        else if (_calendars.Count > 0)
        {
            CalendarListView.SelectedIndex = 0;
        }
    }

    private void ReloadColorRules()
    {
        _keywordRules.Clear();
        foreach (var rule in _service.KeywordColors)
        {
            _keywordRules.Add(KeywordRuleRow.From(rule));
        }

        _categoryRules.Clear();
        foreach (var rule in _service.CategoryColors)
        {
            _categoryRules.Add(CategoryRuleRow.From(rule));
        }
    }

    private void UpdateDetailState()
    {
        var source = SelectedSource;
        var enabled = source is not null;

        NameBox.IsEnabled = enabled;
        ColorBox.IsEnabled = enabled;
        WatchPathBox.IsEnabled = enabled;
        IncrementalRadio.IsEnabled = enabled;
        SyncRadio.IsEnabled = enabled;
        PeriodSyncRadio.IsEnabled = enabled;
        ApplyDetailButton.IsEnabled = enabled;
        ImportIcsButton.IsEnabled = enabled;
        ImportCsvButton.IsEnabled = enabled;
        ImportNowButton.IsEnabled = source is { HasSubscription: true };
        RingImportedCheck.IsEnabled = enabled;
        ApplyDefaultAlarmCheck.IsEnabled = enabled;
        RingImportedCheck.IsChecked = source is { RingImportedAlarms: true };
        ApplyDefaultAlarmCheck.IsChecked = source is { ApplyDefaultAlarms: true };

        DetailHeader.Text = source is null ? "カレンダーの設定" : $"カレンダーの設定 — {source.Name}";
        NameBox.Text = source?.Name ?? string.Empty;
        SetCalendarColorOptions(source?.ColorHex);
        WatchPathBox.Text = source?.WatchPath ?? string.Empty;
        IncrementalRadio.IsChecked = source is null || source.UpdateMode == CalendarUpdateMode.Incremental;
        SyncRadio.IsChecked = source is { UpdateMode: CalendarUpdateMode.Sync };
        PeriodSyncRadio.IsChecked = source is { UpdateMode: CalendarUpdateMode.PeriodSync };
    }

    private void OnCalendarSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateDetailState();

    /// <summary>色の候補を作り直す。パレットに無い色は「任意の色」として先頭に足す。</summary>
    private void SetCalendarColorOptions(string? currentHex)
    {
        _calendarColorOptions.Clear();
        if (!string.IsNullOrWhiteSpace(currentHex) && !ColorOption.IsInPalette(currentHex))
        {
            _calendarColorOptions.Add(new ColorOption { Hex = currentHex, Name = $"任意の色 {currentHex}" });
        }

        foreach (var option in ColorOption.Palette)
        {
            _calendarColorOptions.Add(option);
        }

        ColorBox.SelectedIndex = Math.Max(0, IndexOfOption(currentHex));
    }

    private int IndexOfOption(string? hex)
    {
        for (var i = 0; i < _calendarColorOptions.Count; i++)
        {
            if (string.Equals(_calendarColorOptions[i].Hex, hex, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return 0;
    }

    /// <summary>カラーピッカーで任意の色を選ばせる。決定されなければ null を返す。</summary>
    private async Task<string?> PickColorAsync(string current)
    {
        var picker = new ColorPicker
        {
            Color = MainWindow.ParseColor(current),
            IsAlphaEnabled = false,
            IsColorSliderVisible = true,
            IsHexInputVisible = true,
            ColorSpectrumShape = ColorSpectrumShape.Box,
        };

        var dialog = new ContentDialog
        {
            XamlRoot = RootGrid.XamlRoot,
            Title = "色を指定",
            Content = picker,
            PrimaryButtonText = "決定",
            CloseButtonText = "キャンセル",
            DefaultButton = ContentDialogButton.Primary,
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return null;
        }

        return $"#{picker.Color.R:X2}{picker.Color.G:X2}{picker.Color.B:X2}";
    }

    /// <summary>カレンダーの色をカラーピッカーで指定する。</summary>
    private async void OnPickCustomColorClick(object sender, RoutedEventArgs e)
    {
        var current = (ColorBox.SelectedItem as ColorOption)?.Hex
                      ?? SelectedSource?.ColorHex
                      ?? "#0067C0";

        var hex = await PickColorAsync(current);
        if (hex is null)
        {
            return;
        }

        SetCalendarColorOptions(hex);
        Notify($"色 {hex} を選びました。「変更を適用」で確定します。");
    }

    /// <summary>キーワード・カテゴリ規則の色をカラーピッカーで指定する。</summary>
    private async void OnPickRuleColorClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ColorRuleRow row)
        {
            return;
        }

        var hex = await PickColorAsync(row.SelectedHex);
        if (hex is null)
        {
            return;
        }

        row.SetColor(hex);
        Notify($"色 {hex} を選びました。「色分けを適用」で確定します。");
    }

    // ------------------------------------------------------- カレンダーの追加

    private async void OnAddCalendarClick(object sender, RoutedEventArgs e) => await CreateCalendarAsync(false);

    private async void OnAddHolidayClick(object sender, RoutedEventArgs e) => await CreateCalendarAsync(true);

    private async Task CreateCalendarAsync(bool holiday)
    {
        var input = new TextBox
        {
            PlaceholderText = "カレンダー名",
            Text = holiday ? "祝日" : "個人用",
        };
        var dialog = new ContentDialog
        {
            XamlRoot = RootGrid.XamlRoot,
            RequestedTheme = RootGrid.ActualTheme, // 入力欄の色を画面の明暗に合わせる
            Title = holiday ? "祝日カレンダーを作成" : "カレンダーを作成",
            Content = input,
            PrimaryButtonText = "作成",
            CloseButtonText = "キャンセル",
            DefaultButton = ContentDialogButton.Primary,
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary || string.IsNullOrWhiteSpace(input.Text))
        {
            return;
        }

        var created = await _service.AddCalendarAsync(input.Text.Trim(), isHolidayCalendar: holiday);
        ReloadCalendars();
        CalendarListView.SelectedItem = _calendars.FirstOrDefault(c => c.Source.Id == created.Id);
        Notify($"カレンダー「{created.Name}」を作成しました。購読ファイルを設定すると自動で取り込みます。");
        _owner.RefreshFromSettings();
    }

    private async void OnRemoveCalendarClick(object sender, RoutedEventArgs e)
    {
        var source = SelectedSource;
        if (source is null)
        {
            return;
        }

        var dialog = new ContentDialog
        {
            XamlRoot = RootGrid.XamlRoot,
            Title = "カレンダーを削除",
            Content = $"「{source.Name}」と、その予定（マスタ）を削除します。購読元のファイルは削除しません。",
            PrimaryButtonText = "削除",
            CloseButtonText = "キャンセル",
            DefaultButton = ContentDialogButton.Close,
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        _service.RemoveSource(source.Id);
        ReloadCalendars();
        UpdateDetailState();
        _owner.RefreshFromSettings();
    }

    // --------------------------------------------------- カレンダー個別の設定

    private async void OnBrowseWatchPathClick(object sender, RoutedEventArgs e)
    {
        var path = await PickFileAsync(".ics");
        if (path is not null)
        {
            WatchPathBox.Text = path;
        }
    }

    private void OnClearWatchPathClick(object sender, RoutedEventArgs e) => WatchPathBox.Text = string.Empty;

    private async void OnApplyDetailClick(object sender, RoutedEventArgs e)
    {
        var source = SelectedSource;
        if (source is null)
        {
            return;
        }

        try
        {
            var name = NameBox.Text.Trim();
            if (name.Length > 0 && name != source.Name)
            {
                _service.RenameSource(source.Id, name);
            }

            if (ColorBox.SelectedItem is ColorOption color)
            {
                _service.SetColor(source.Id, color.Hex);
            }

            _service.SetAlarmOptions(
                source.Id, RingImportedCheck.IsChecked == true, ApplyDefaultAlarmCheck.IsChecked == true);

            // どれも選ばれていなければ、今の方式を変えない（黙って増分更新にしない）。
            var mode = SyncRadio.IsChecked == true ? CalendarUpdateMode.Sync
                : PeriodSyncRadio.IsChecked == true ? CalendarUpdateMode.PeriodSync
                : IncrementalRadio.IsChecked == true ? CalendarUpdateMode.Incremental
                : source.UpdateMode;
            await _service.SetSubscriptionAsync(source.Id, WatchPathBox.Text.Trim(), mode);

            ReloadCalendars();
            UpdateDetailState();
            Notify("設定を適用しました。");
            _owner.RefreshFromSettings();
        }
        catch (Exception ex)
        {
            Notify($"設定を適用できませんでした: {ex.Message}");
        }
    }

    private async void OnImportNowClick(object sender, RoutedEventArgs e)
    {
        var source = SelectedSource;
        if (source is null || !source.HasSubscription)
        {
            return;
        }

        var count = await _service.ImportFromSubscriptionAsync(source.Id);
        UpdateDetailState();
        Notify($"購読ファイルから {count} 件を読み込みました。");
        _owner.RefreshFromSettings();
    }

    private async void OnImportIcsClick(object sender, RoutedEventArgs e)
    {
        var source = SelectedSource;
        if (source is null)
        {
            return;
        }

        var path = await PickFileAsync(".ics");
        if (path is null)
        {
            return;
        }

        try
        {
            var count = await _service.ImportIcsAsync(source.Id, path);
            UpdateDetailState();
            Notify($"{count} 件を取り込みました（UID 重複は上書き更新）。");
            _owner.RefreshFromSettings();
        }
        catch (Exception ex)
        {
            Notify($"インポートに失敗しました: {ex.Message}");
        }
    }

    private async void OnImportCsvClick(object sender, RoutedEventArgs e)
    {
        var source = SelectedSource;
        if (source is null)
        {
            return;
        }

        var path = await PickFileAsync(".csv");
        if (path is null)
        {
            return;
        }

        try
        {
            var count = await _service.ImportHolidayCsvAsync(source.Id, path);
            ReloadCalendars();
            UpdateDetailState();
            Notify($"祝日 {count} 件を取り込みました。");
            _owner.RefreshFromSettings();
        }
        catch (Exception ex)
        {
            Notify($"インポートに失敗しました: {ex.Message}");
        }
    }

    // ---------------------------------------------------------------- 色分け

    private void OnAddKeywordRuleClick(object sender, RoutedEventArgs e) =>
        _keywordRules.Add(new KeywordRuleRow());

    private void OnRemoveKeywordRuleClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is KeywordRuleRow row)
        {
            _keywordRules.Remove(row);
        }
    }

    private void OnAddCategoryRuleClick(object sender, RoutedEventArgs e) =>
        _categoryRules.Add(new CategoryRuleRow());

    private void OnRemoveCategoryRuleClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is CategoryRuleRow row)
        {
            _categoryRules.Remove(row);
        }
    }

    private void OnApplyColorRulesClick(object sender, RoutedEventArgs e)
    {
        _service.SetColorRules(
            _keywordRules.Select(r => r.ToRule()),
            _categoryRules.Select(r => r.ToRule()));

        ReloadColorRules();
        Notify("色分けを適用しました。");
        _owner.RefreshFromSettings();
    }

    // ---------------------------------------------------------------- テーマ

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressThemeChange)
        {
            return;
        }

        var theme = ThemeSelector.SelectedIndex switch
        {
            0 => AppTheme.Light,
            1 => AppTheme.Dark,
            _ => AppTheme.System,
        };

        _service.Theme = theme;
        ApplyTheme(theme);
        _owner.ApplyTheme(theme);
    }

    // ------------------------------------------------------------ 表示・フォント

    /// <summary>フォントの選択肢。先頭は「システム既定」（空文字）。</summary>
    private static readonly IReadOnlyList<string> FontChoices =
        new[] { FontOptions.System }.Concat(FontOptions.Families).ToArray();

    private static string FontLabel(string family) =>
        string.IsNullOrEmpty(family) ? "システム既定" : family;

    private static int FontIndexOf(string family)
    {
        for (var i = 0; i < FontChoices.Count; i++)
        {
            if (string.Equals(FontChoices[i], family, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return 0;
    }

    private void InitializeAppearance()
    {
        _suppressAppearanceChange = true;

        ColorPresetBox.ItemsSource = ColorPresets.All.Select(p => p.Name).ToList();
        ColorPresetBox.SelectedIndex = Math.Max(
            0, ColorPresets.All.ToList().FindIndex(p => p.Id == _service.ColorPresetId));
        UpdatePresetPreview();

        CustomTitleBarCheck.IsChecked = _service.UseCustomTitleBar;
        StatusBarCheck.IsChecked = _service.ShowStatusBar;
        TrayCheck.IsChecked = _service.ResideInTray;
        StartupCheck.IsChecked = ReadStartupState();
        InitializeAppIconSelector();

        var labels = FontChoices.Select(FontLabel).ToList();
        UiFontBox.ItemsSource = labels;
        EventFontBox.ItemsSource = labels.ToList();
        UiFontBox.SelectedIndex = FontIndexOf(_service.UiFontFamily);
        EventFontBox.SelectedIndex = FontIndexOf(_service.EventFontFamily);

        _suppressAppearanceChange = false;
    }

    /// <summary>選択中のカラーテーマの色見本と、テーマ設定との関係の説明を出す。</summary>
    private void UpdatePresetPreview()
    {
        var preset = SelectedPreset;
        PresetPreview.ItemsSource = preset.Palette
            .Select(c => new ColorOption { Hex = c.Hex, Name = c.Name })
            .ToList();

        ThemeSelector.IsEnabled = preset.Base == PresetBase.FollowSetting;
        PresetHint.Text = preset.Base switch
        {
            PresetBase.Light => $"「{preset.Name}」はライト表示のテーマです。下のテーマ設定は使いません。",
            PresetBase.Dark => $"「{preset.Name}」はダーク表示のテーマです。下のテーマ設定は使いません。",
            _ => "下のテーマ設定（ライト / ダーク / システム）に従います。",
        };
    }

    private ColorPreset SelectedPreset =>
        ColorPresets.All[Math.Clamp(ColorPresetBox.SelectedIndex, 0, ColorPresets.All.Count - 1)];

    private void OnColorPresetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressAppearanceChange)
        {
            return;
        }

        var preset = SelectedPreset;
        _service.ColorPresetId = preset.Id;
        UpdatePresetPreview();

        // 予定の色の候補を差し替える。設定済みのカレンダーの色はそのまま残す。
        ColorOption.SetPalette(preset.Palette);
        ReloadColorRules();
        UpdateDetailState();

        // 以降に作られる要素へ効かせる。すでに表示中のコントロールは再起動で切り替わる。
        App.ApplyColorPreset(preset);
        ApplyTheme(_service.Theme);
        _owner.RefreshFromSettings();
        Notify($"カラーテーマを「{preset.Name}」にしました。ボタンなど一部の表示は次回起動時に切り替わります。");
    }

    /// <summary>アイコンの候補を、実際のアイコンの見本付きで並べる。</summary>
    private void InitializeAppIconSelector()
    {
        var assets = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets");
        foreach (var option in AppIcons.All)
        {
            var label = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Margin = new Thickness(0, 0, 32, 0), // 横に並ぶ選択肢どうしの間を空ける
            };
            var file = System.IO.Path.Combine(assets, option.FileName);
            if (File.Exists(file))
            {
                var image = new Image { Width = IconSampleSize, Height = IconSampleSize };
                image.Loaded += (_, _) =>
                {
                    // Loaded はタブの再表示などで何度も来るので、読み込みと倍率の監視は 1 度だけ始める。
                    if (image.Tag is null)
                    {
                        image.Tag = file;
                        LoadIconSample(image, file);
                    }
                };
                label.Children.Add(image);
            }

            label.Children.Add(new TextBlock { Text = option.Name, VerticalAlignment = VerticalAlignment.Center });
            AppIconSelector.Items.Add(label);
        }

        AppIconSelector.SelectedIndex = Math.Max(
            0, AppIcons.All.ToList().FindIndex(o => o.Id == _service.AppIconId));
    }

    /// <summary>アイコンの見本の大きさ（論理ピクセル）。</summary>
    private const double IconSampleSize = 32;

    /// <summary>
    /// アイコンの見本を、表示倍率に合ったフレームで読み込む。<c>BitmapImage</c> に .ico をそのまま渡すと
    /// 先頭の 256px のフレームを縮めて描き、小さいサイズ用に描き分けたフレームが使われずに滲む。
    /// そこで表示する物理ピクセルの大きさのフレーム（PNG）を <see cref="IcoFrames"/> で選んで渡す。
    /// 別の倍率のモニターへ移ったときは選び直す。
    /// </summary>
    private static void LoadIconSample(Image image, string file)
    {
        if (image.XamlRoot is not { } root)
        {
            return;
        }

        var loaded = -1;
        var generation = 0;
        async void Reload()
        {
            var pixels = IcoFrames.PhysicalSize(IconSampleSize, root.RasterizationScale);
            if (pixels == loaded)
            {
                return;
            }

            loaded = pixels;

            // 読み込みの途中で倍率が変わると、古い倍率の読み込みが後から終わることがある。最新のものだけを出す。
            var current = ++generation;
            try
            {
                var bytes = await File.ReadAllBytesAsync(file);
                if (current != generation)
                {
                    return;
                }

                if (IcoFrames.Select(IcoFrames.Read(bytes), pixels) is not { } frame)
                {
                    image.Source = new BitmapImage(new Uri(file));
                    return;
                }

                using var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
                using (var writer = new Windows.Storage.Streams.DataWriter(stream))
                {
                    writer.WriteBytes(bytes.AsSpan(frame.Offset, frame.Length).ToArray());
                    await writer.StoreAsync();
                    writer.DetachStream();
                }

                stream.Seek(0);
                var bitmap = new BitmapImage();
                await bitmap.SetSourceAsync(stream);
                if (current == generation)
                {
                    image.Source = bitmap;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 見本が出ないだけなので、設定画面は続けて使えるようにする。
            }
        }

        root.Changed += (_, _) => Reload();
        Reload();
    }

    private void OnAppIconChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressAppearanceChange || AppIconSelector.SelectedIndex < 0)
        {
            return;
        }

        var option = AppIcons.All[Math.Min(AppIconSelector.SelectedIndex, AppIcons.All.Count - 1)];

        // RadioButtons はタブを初めて表示したときに初期選択を反映し直し、ここが呼ばれる。
        // 選択が変わっていなければ何もしない（開いただけで「変更しました」と出さない）。
        if (option.Id == _service.AppIconId)
        {
            return;
        }

        _service.AppIconId = option.Id;

        // 開いているウィンドウ（設定画面とメインウィンドウ）へすぐ反映する。AppUserModelID もアイコンごとの値に
        // 付け替わるので、起動中のタスクバーのボタンとピン留め用のアイコンも変わる。
        // ミニカレンダーは開くたびに作り直すので、次に開いたときに切り替わる。
        MainWindow.ApplyWindowIcon(AppWindow);
        MainWindow.ApplyWindowIcon(_owner.AppWindow);
        Notify($"アプリのアイコンを「{option.Name}」にしました。ピン留めはアイコンごとに別になります。ピン留めしている場合は、このアイコンで付け直してください。");
    }

    // ------------------------------------------------------------------ 通知

    private TimedAlarmInput? _defaultTimedAlarms;
    private AllDayAlarmInput? _defaultAllDayAlarms;

    private void InitializeNotifications()
    {
        NotificationCheck.IsChecked = _service.NotificationsEnabled;

        var defaults = _service.AlarmDefaults;
        _defaultTimedAlarms = new TimedAlarmInput(defaults.Timed);
        _defaultAllDayAlarms = new AllDayAlarmInput(defaults.AllDay);
        _defaultTimedAlarms.Changed += OnDefaultAlarmsChanged;
        _defaultAllDayAlarms.Changed += OnDefaultAlarmsChanged;
        DefaultTimedAlarmHost.Child = _defaultTimedAlarms.Panel;
        DefaultAllDayAlarmHost.Child = _defaultAllDayAlarms.Panel;
    }

    private void OnNotificationToggled(object sender, RoutedEventArgs e)
    {
        _service.NotificationsEnabled = NotificationCheck.IsChecked == true;
        Notify(_service.NotificationsEnabled ? "予定の通知を出します。" : "予定の通知をやめました。");
    }

    private void OnDefaultAlarmsChanged()
    {
        _service.AlarmDefaults = new AlarmDefaults(_defaultTimedAlarms!.Read(), _defaultAllDayAlarms!.Read());
        Notify("既定の通知を変更しました。このアプリで追加済みの予定の通知は変わりません。");
    }

    // ------------------------------------------------------------ 表示の切り替え

    private void OnStatusBarToggled(object sender, RoutedEventArgs e)
    {
        if (_suppressAppearanceChange)
        {
            return;
        }

        _service.ShowStatusBar = StatusBarCheck.IsChecked == true;
        _owner.RefreshFromSettings();
    }

    private void OnTrayToggled(object sender, RoutedEventArgs e)
    {
        if (_suppressAppearanceChange)
        {
            return;
        }

        _service.ResideInTray = TrayCheck.IsChecked == true;
        App.Instance.ApplyTraySetting(_service.ResideInTray);
        Notify(_service.ResideInTray
            ? "通知領域に常駐します。メインウィンドウを閉じてもアプリは終了しません。"
            : "通知領域への常駐をやめました。メインウィンドウを閉じるとアプリを終了します。");
    }

    /// <summary>スタートアップの登録状態。設定ファイルではなくレジストリの登録を正とする。</summary>
    private static bool ReadStartupState()
    {
        try
        {
            return RegistryStartupStore.CreateRegistration().IsEnabled;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    private void OnStartupToggled(object sender, RoutedEventArgs e)
    {
        if (_suppressAppearanceChange)
        {
            return;
        }

        var enable = StartupCheck.IsChecked == true;
        try
        {
            RegistryStartupStore.CreateRegistration().SetEnabled(enable);
            Notify(enable
                ? "Windows へのサインイン時に起動するよう登録しました。"
                : "Windows へのサインイン時の起動をやめました。");
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            // 登録できなかったら、実際の状態へ表示を戻す。
            _suppressAppearanceChange = true;
            StartupCheck.IsChecked = ReadStartupState();
            _suppressAppearanceChange = false;
            Notify($"スタートアップの設定を変更できませんでした: {ex.Message}");
        }
    }

    private void OnCustomTitleBarToggled(object sender, RoutedEventArgs e)
    {
        if (_suppressAppearanceChange)
        {
            return;
        }

        _service.UseCustomTitleBar = CustomTitleBarCheck.IsChecked == true;
        _owner.RefreshFromSettings();
        Notify(_service.UseCustomTitleBar
            ? "独自のタイトルバーに切り替えました。"
            : "OS 標準のタイトルバーに戻しました。");
    }

    private void OnFontChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressAppearanceChange)
        {
            return;
        }

        _service.UiFontFamily = FontChoices[Math.Clamp(UiFontBox.SelectedIndex, 0, FontChoices.Count - 1)];
        _service.EventFontFamily = FontChoices[Math.Clamp(EventFontBox.SelectedIndex, 0, FontChoices.Count - 1)];

        // 以降に作られる要素へ効かせる。すでに表示中のボタン類は再起動で切り替わる。
        App.ApplyUiFont(_service.UiFontFamily);
        _owner.RefreshFromSettings();
        Notify("フォントを変更しました。ボタンなど一部の表示は次回起動時に切り替わります。");
    }

    private void ApplyTheme(AppTheme theme)
    {
        // 明暗が決まっているカラーテーマでは、そちらを優先する（メイン画面と同じ扱い）。
        RootGrid.RequestedTheme = _service.ColorPreset.Base switch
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

    /// <summary>タイトルバーはシステム描画のため、実効テーマを明示的に反映する。</summary>
    private void ApplyTitleBarTheme()
    {
        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            var appWindow = AppWindow.GetFromWindowId(Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd));
            var isDark = RootGrid.ActualTheme == ElementTheme.Dark;
            appWindow.TitleBar.PreferredTheme = isDark ? TitleBarTheme.Dark : TitleBarTheme.Light;

            // 設定画面は OS 標準のタイトルバーのまま、配色だけカラーテーマへ合わせる。
            MainWindow.ApplyCaptionColors(
                appWindow.TitleBar, isDark, _service.ColorPreset, transparentBackground: false);
            MainWindow.ApplyWindowIcon(appWindow);
        }
        catch (Exception)
        {
            // タイトルバーの見た目だけの問題なので、失敗しても処理を続ける。
        }
    }

    // ------------------------------------------------------------------ 補助

    private void Notify(string message) => SettingsStatusText.Text = message;

    private async Task<string?> PickFileAsync(string extension)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        picker.FileTypeFilter.Add(extension);
        WinRT.Interop.InitializeWithWindow.Initialize(
            picker, WinRT.Interop.WindowNative.GetWindowHandle(this));

        var file = await picker.PickSingleFileAsync();
        return file?.Path;
    }
}
