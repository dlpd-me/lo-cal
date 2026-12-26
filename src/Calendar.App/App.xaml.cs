using Calendar.Core.Models;
using Calendar.Core.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Calendar.App;

public partial class App : Application
{
    private Window? _window;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            // 予期しない例外で常駐アプリを落とさない。
            e.Handled = true;
            System.Diagnostics.Debug.WriteLine(e.Exception);
        };
    }

    /// <summary>アプリ全体で 1 つのカレンダーサービスを共有する。</summary>
    public static CalendarService Calendar { get; } = new();

    /// <summary>
    /// UI フォントをアプリ全体のリソースへ反映する。
    /// 暗黙スタイルは適用後に生成される要素へ効くため、ウィンドウを作る前に呼ぶ。
    /// 未インストールのフォントを指定しても、XAML 側が代替フォントへ落とすため落ちない。
    /// </summary>
    internal static void ApplyUiFont(string family)
    {
        if (string.IsNullOrEmpty(family))
        {
            // システム既定のまま使う。
            return;
        }

        var font = new FontFamily(family);
        Current.Resources["ContentControlThemeFontFamily"] = font;

        // TextBlock は Control ではないため、上のリソースだけでは切り替わらない。
        var style = new Style(typeof(TextBlock));
        style.Setters.Add(new Setter(TextBlock.FontFamilyProperty, font));
        Current.Resources[typeof(TextBlock)] = style;
    }

    /// <summary>
    /// カラーテーマのプリセットを WinUI のテーマリソースへ流し込む。
    ///
    /// ここで差し替えるのは標準コントロールが参照するキーだけで、カレンダーの描画色は
    /// <see cref="MainWindow"/> がプリセットから直接読む。フォントと同じく、リソースの
    /// 差し替えは要素が作られる前でないと行き渡らないため、ウィンドウ生成前に呼ぶ。
    /// </summary>
    internal static void ApplyColorPreset(ColorPreset preset)
    {
        // 前のプリセットの色を外してから入れ直す。外さないと、Windows 標準へ戻しても前の色が残る。
        if (_presetOverrides is not null)
        {
            Current.Resources.MergedDictionaries.Remove(_presetOverrides);
            _presetOverrides = null;
        }

        ApplyPlaceholderColor(preset);

        // 既定（Windows 標準）は WinUI の色をそのまま使う。
        if (preset.Background is null && preset.Accent is null)
        {
            return;
        }

        var overrides = new ResourceDictionary();
        var background = Parse(preset.Background);
        var layer = Parse(preset.Layer) ?? background;
        var text = Parse(preset.TextPrimary);

        if (background is Color bg)
        {
            overrides["ApplicationPageBackgroundThemeBrush"] = new SolidColorBrush(bg);
            overrides["SolidBackgroundFillColorBaseBrush"] = new SolidColorBrush(bg);
            overrides["SolidBackgroundFillColorSecondaryBrush"] = new SolidColorBrush(bg);
        }

        if (layer is Color face)
        {
            overrides["LayerFillColorDefaultBrush"] = new SolidColorBrush(face);
            overrides["CardBackgroundFillColorDefaultBrush"] = new SolidColorBrush(face);
            overrides["SolidBackgroundFillColorTertiaryBrush"] = new SolidColorBrush(face);
        }

        // ボタンの通常・ホバー・押下。文字色を少しずつ混ぜて段階を作る。
        // 通常とホバーを同じ色にすると、マウスを載せても反応が見えなくなる。
        if (layer is Color buttonFace && text is Color fg)
        {
            var hover = Mix(buttonFace, fg, 0.10);
            var pressed = Mix(buttonFace, fg, 0.18);

            SetFill(overrides, "ControlFillColorDefault", buttonFace);
            SetFill(overrides, "ControlFillColorSecondary", hover);
            SetFill(overrides, "ControlFillColorTertiary", pressed);
            SetFill(overrides, "ControlFillColorDisabled", buttonFace);

            // WinUI のコントロール別キー（ButtonBackground など）は、既定の辞書の中で
            // StaticResource として解決済みのため、上の色を差し替えても届かない。
            // 見た目に効かせるにはキーごとに直接指定する必要がある。
            SetBrush(overrides, buttonFace, "ButtonBackground", "ToggleButtonBackground");
            SetBrush(overrides, hover, "ButtonBackgroundPointerOver", "ToggleButtonBackgroundPointerOver");
            SetBrush(overrides, pressed, "ButtonBackgroundPressed", "ToggleButtonBackgroundPressed");
            SetBrush(overrides, buttonFace, "ButtonBackgroundDisabled", "ToggleButtonBackgroundDisabled");
            SetBrush(
                overrides, fg,
                "ButtonForeground", "ButtonForegroundPointerOver", "ButtonForegroundPressed",
                "ToggleButtonForeground", "ToggleButtonForegroundPointerOver", "ToggleButtonForegroundPressed");
        }

        // 背景に直接乗る要素（一覧の行、枠なしボタン）のホバー・選択。
        if (background is Color surface && text is Color fg2)
        {
            overrides["SubtleFillColorSecondaryBrush"] = new SolidColorBrush(Mix(surface, fg2, 0.08));
            overrides["SubtleFillColorTertiaryBrush"] = new SolidColorBrush(Mix(surface, fg2, 0.14));
            overrides["ListViewItemBackgroundPointerOver"] = new SolidColorBrush(Mix(surface, fg2, 0.08));
            overrides["ListViewItemBackgroundSelected"] = new SolidColorBrush(Mix(surface, fg2, 0.14));
            overrides["ListViewItemBackgroundSelectedPointerOver"] =
                new SolidColorBrush(Mix(surface, fg2, 0.20));
            overrides["TextFillColorDisabledBrush"] = new SolidColorBrush(Mix(surface, fg2, 0.45));
        }

        if (Parse(preset.Stroke) is Color stroke)
        {
            var brush = new SolidColorBrush(stroke);
            overrides["CardStrokeColorDefaultBrush"] = brush;
            overrides["DividerStrokeColorDefaultBrush"] = brush;
            // ボタンの枠は Color から作られるグラデーションを経由するため、色そのものも差し替える。
            SetFill(overrides, "ControlStrokeColorDefault", stroke);
            SetFill(overrides, "ControlStrokeColorSecondary", stroke);
            SetBrush(
                overrides, stroke,
                "ButtonBorderBrush", "ButtonBorderBrushPointerOver", "ButtonBorderBrushPressed",
                "ToggleButtonBorderBrush", "ToggleButtonBorderBrushPointerOver",
                "ToggleButtonBorderBrushPressed");
        }

        if (text is Color primary)
        {
            overrides["TextFillColorPrimaryBrush"] = new SolidColorBrush(primary);
        }

        if (Parse(preset.TextSecondary) is Color secondary)
        {
            overrides["TextFillColorSecondaryBrush"] = new SolidColorBrush(secondary);
            overrides["TextFillColorTertiaryBrush"] = new SolidColorBrush(secondary);
        }

        if (Parse(preset.Accent) is Color accent)
        {
            overrides["SystemAccentColor"] = accent;
            overrides["AccentFillColorDefaultBrush"] = new SolidColorBrush(accent);
            overrides["AccentFillColorSecondaryBrush"] = new SolidColorBrush(WithAlpha(accent, 230));
            overrides["AccentFillColorTertiaryBrush"] = new SolidColorBrush(WithAlpha(accent, 204));
            overrides["AccentTextFillColorPrimaryBrush"] = new SolidColorBrush(accent);
            // アクセントの上に載る文字。淡いアクセントでも読めるよう明度から選ぶ。
            var onAccent = MainWindow.ContrastText(accent);
            overrides["TextOnAccentFillColorPrimaryBrush"] = new SolidColorBrush(onAccent);

            // 選択中（チェック状態）の表示切替・サイドバー切替ボタン。
            // ここもコントロール別キーを直接指定しないとアクセント色が反映されない。
            SetBrush(overrides, accent, "ToggleButtonBackgroundChecked", "AccentButtonBackground");
            SetBrush(
                overrides, WithAlpha(accent, 230),
                "ToggleButtonBackgroundCheckedPointerOver", "AccentButtonBackgroundPointerOver");
            SetBrush(
                overrides, WithAlpha(accent, 204),
                "ToggleButtonBackgroundCheckedPressed", "AccentButtonBackgroundPressed");
            SetBrush(
                overrides, accent,
                "ToggleButtonBorderBrushChecked", "ToggleButtonBorderBrushCheckedPointerOver",
                "ToggleButtonBorderBrushCheckedPressed", "AccentButtonBorderBrush");
            SetBrush(
                overrides, onAccent,
                "ToggleButtonForegroundChecked", "ToggleButtonForegroundCheckedPointerOver",
                "ToggleButtonForegroundCheckedPressed",
                "AccentButtonForeground", "AccentButtonForegroundPointerOver",
                "AccentButtonForegroundPressed");
        }

        // 後から結合した辞書が優先される。
        // テーマ別の辞書に入れ、ハイコントラストには空の辞書を置く。明暗を問わない辞書に入れると、
        // ハイコントラストでも専用の色よりプリセットの色が優先される。ライトは Default を使う。
        _presetOverrides = new ResourceDictionary();
        _presetOverrides.ThemeDictionaries["Default"] = overrides;
        _presetOverrides.ThemeDictionaries["HighContrast"] = new ResourceDictionary();
        Current.Resources.MergedDictionaries.Add(_presetOverrides);
    }

    /// <summary>
    /// 入力欄のプレースホルダーを本文よりはっきり薄くする。色は Core の <see cref="PlaceholderColors"/> で決める。
    /// ボタンと違い、<c>TextControlPlaceholderForeground</c> などのキーを上書きしても TextBox のテンプレートには届かないため、
    /// App.xaml の TextBox の暗黙スタイルを、プリセットの色を持つものに差し替える。
    /// Windows 標準（色を持たないプリセット）は App.xaml のスタイルのまま使う。
    /// </summary>
    private static void ApplyPlaceholderColor(ColorPreset preset)
    {
        // App.xaml で決めたスタイル。プリセットから Windows 標準へ戻すときに使う。
        _standardTextBoxStyle ??= (Style)Current.Resources[typeof(TextBox)];

        // ハイコントラストでは、専用の色を持つ App.xaml のスタイルを使う。
        if (Accessibility.HighContrast || PlaceholderColors.Resolve(preset) is not { } hex)
        {
            Current.Resources[typeof(TextBox)] = _standardTextBoxStyle;
            return;
        }

        var style = new Style(typeof(TextBox)) { BasedOn = (Style)Current.Resources["DefaultTextBoxStyle"] };
        style.Setters.Add(new Setter(
            TextBox.PlaceholderForegroundProperty, new SolidColorBrush(MainWindow.ParseColor(hex))));
        Current.Resources[typeof(TextBox)] = style;
    }

    /// <summary>今のプリセットの色を入れた辞書。切り替えるときに外せるよう 1 つだけ持つ。</summary>
    private static ResourceDictionary? _presetOverrides;

    private static Style? _standardTextBoxStyle;

    private static readonly Windows.UI.ViewManagement.AccessibilitySettings Accessibility = new();

    /// <summary>
    /// コードから描く部分のブラシを、<paramref name="element"/> の明暗に合わせて作る。
    /// <c>Current.Resources</c> から直接取ると Windows の明暗の色になるため、必ずこちらを使う（<see cref="ThemeColors"/>）。
    /// </summary>
    internal static Brush ThemeBrush(FrameworkElement element, ThemeColor color, ColorPreset preset)
    {
        if (Accessibility.HighContrast)
        {
            return (Brush)Current.Resources[ThemeColors.BrushKey(color)];
        }

        var dark = element.ActualTheme == ElementTheme.Dark;
        return new SolidColorBrush(ThemeColors.Resolve(color, preset, dark) is { } hex
            ? MainWindow.ParseColor(hex)
            : (Color)Current.Resources[ThemeColors.AccentResourceKey(dark)]);
    }

    /// <summary>同じ色のブラシを複数のキーへ登録する。</summary>
    private static void SetBrush(ResourceDictionary target, Color color, params string[] keys)
    {
        var brush = new SolidColorBrush(color);
        foreach (var key in keys)
        {
            target[key] = brush;
        }
    }

    /// <summary>色とブラシの両方を登録する。WinUI 側に Color を参照する定義があるため。</summary>
    private static void SetFill(ResourceDictionary target, string key, Color color)
    {
        target[key] = color;
        target[key + "Brush"] = new SolidColorBrush(color);
    }

    private static Color? Parse(string? hex) =>
        string.IsNullOrWhiteSpace(hex) ? null : MainWindow.ParseColor(hex);

    /// <summary><paramref name="baseColor"/> に <paramref name="overlay"/> を割合で混ぜる。</summary>
    private static Color Mix(Color baseColor, Color overlay, double amount)
    {
        byte Blend(byte b, byte o) => (byte)Math.Clamp(Math.Round(b + ((o - b) * amount)), 0, 255);
        return Color.FromArgb(
            255, Blend(baseColor.R, overlay.R), Blend(baseColor.G, overlay.G), Blend(baseColor.B, overlay.B));
    }

    private static Color WithAlpha(Color color, byte alpha) =>
        Color.FromArgb(alpha, color.R, color.G, color.B);

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // 設定の読み込みは ICS の解析を伴わないため、ウィンドウ生成前に同期で済ませる。
        // フォントの暗黙スタイルとテーマリソースは、要素が作られる前でないと行き渡らない。
        Calendar.LoadSettings();

        // ウィンドウを作る前に、タスクバーのグループとピン留めの単位になる ID を付ける。
        // ID はアイコンごとに分かれるので、設定を読んでから選ばれているアイコンの ID にする。
        WindowAppIdentity.ApplyToProcess(Calendar.AppIcon.AppUserModelId);
        ApplyUiFont(Calendar.UiFontFamily);
        ApplyColorPreset(Calendar.ColorPreset);

        ApplyTraySetting(Calendar.ResideInTray);

        _notifier = new AlarmNotifier(Calendar, OpenFromNotification);
        _notifier.Register("Calendar", Path.Combine(AppContext.BaseDirectory, "Assets", Calendar.AppIcon.FileName));
        ShowMainWindow();

        // 2 つ目の起動は Program.Main で止め、ここ（起動中のプロセス）へメインウィンドウの前面表示を頼む。
        // 合図はスレッドプールで届くため UI スレッドへ移す。
        var dispatcher = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        if (Program.Guard is { } guard)
        {
            guard.ActivationRequested += () => dispatcher.TryEnqueue(() => ShowMainWindow(bringToFront: true));
        }
    }

    // ------------------------------------------------------------ 常駐

    private TrayIcon? _tray;
    private MiniCalendarWindow? _mini;
    private AlarmNotifier? _notifier;
    private Task? _started;

    /// <summary>ミニカレンダーがフォーカスを失って閉じた時刻。アイコンのクリックで閉じた直後に開き直さないため。</summary>
    private DateTime _miniClosedAt;

    internal static App Instance => (App)Current;

    /// <summary>
    /// 購読の監視と初回読み込みを 1 度だけ行う。常駐中はメインウィンドウを閉じて開き直すため、
    /// ウィンドウごとに始めると購読を張り直してしまう。
    /// </summary>
    internal static Task EnsureStartedAsync() => Instance._started ??= Instance.StartCalendarAsync();

    private async Task StartCalendarAsync()
    {
        try
        {
            await Calendar.StartAsync();
        }
        finally
        {
            _notifier?.Start();
        }
    }

    /// <summary>通知のクリック。メインウィンドウを前面に出し、その予定の日を選ぶ。</summary>
    private void OpenFromNotification(DateOnly? date)
    {
        ShowMainWindow(bringToFront: true);
        if (date is { } d)
        {
            (_window as MainWindow)?.GoToDate(d);
        }
    }

    /// <summary>
    /// 通知領域への常駐を切り替える。常駐中はメインウィンドウを閉じてもアプリを終了しない
    /// （<see cref="DispatcherShutdownMode.OnExplicitShutdown"/>）。
    /// </summary>
    internal void ApplyTraySetting(bool reside)
    {
        DispatcherShutdownMode = reside ? DispatcherShutdownMode.OnExplicitShutdown : DispatcherShutdownMode.OnLastWindowClose;
        if (reside && _tray is null)
        {
            _tray = new TrayIcon("Calendar");
            _tray.Clicked += ToggleMiniCalendar;
            _tray.OpenMainRequested += ShowMainWindow;
            _tray.ExitRequested += ExitApplication;
        }
        else if (!reside && _tray is not null)
        {
            _tray.Dispose();
            _tray = null;
            _mini?.Close();
        }
    }

    internal void ShowMainWindow() => ShowMainWindow(bringToFront: false);

    /// <param name="bringToFront">
    /// 別プロセス（2 つ目の起動）からの依頼のとき true。<c>Activate()</c> だけでは前面に出ず
    /// タスクバーが点滅するだけになるため、明示的に前面化する（権利は依頼側が渡している）。
    /// </param>
    private void ShowMainWindow(bool bringToFront)
    {
        if (_window is null)
        {
            var window = new MainWindow();
            window.Closed += OnMainWindowClosed;
            _window = window;
        }

        if (_window.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter
            {
                State: Microsoft.UI.Windowing.OverlappedPresenterState.Minimized,
            } presenter)
        {
            presenter.Restore();
        }

        _window.Activate();
        if (bringToFront)
        {
            SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(_window));
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    /// <summary>
    /// メインウィンドウを閉じた。常駐中はウィンドウを破棄したままにしてメモリを返し、
    /// 次に開くときに作り直す（隠すだけだと描画済みの要素を抱え続ける）。
    /// </summary>
    private void OnMainWindowClosed(object sender, WindowEventArgs args)
    {
        _window = null;
        if (_tray is null)
        {
            ExitApplication();
            return;
        }

        MemoryTrimmer.Request();
    }

    private void ToggleMiniCalendar(int x, int y)
    {
        if (_mini is not null)
        {
            _mini.Close();
            return;
        }

        // アイコンのクリックでミニカレンダーがフォーカスを失って閉じた直後なら、開き直さない。
        if (DateTime.UtcNow - _miniClosedAt < TimeSpan.FromMilliseconds(400))
        {
            return;
        }

        var mini = new MiniCalendarWindow(Calendar);
        mini.OpenMainRequested += ShowMainWindow;
        mini.Closed += (_, _) =>
        {
            _mini = null;
            _miniClosedAt = DateTime.UtcNow;
            MemoryTrimmer.Request();
        };
        _mini = mini;
        mini.ShowAt(x, y);
    }

    private void ExitApplication()
    {
        _mini?.Close();
        if (_window is { } window)
        {
            // 閉じる処理（ウィンドウ位置の保存）を通してから終了する。
            window.Closed -= OnMainWindowClosed;
            _window = null;
            window.Close();
        }

        _tray?.Dispose();
        _tray = null;
        _notifier?.Dispose();
        _notifier = null;
        Calendar.Dispose();
        Exit();
    }
}
