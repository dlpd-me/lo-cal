using System.Runtime.InteropServices;
using Calendar.Core.Services;
using Microsoft.Win32;

namespace Calendar.App;

/// <summary>
/// 通知領域のアイコン。
///
/// WinUI3 には通知領域の API が無いため Win32 の <c>Shell_NotifyIcon</c> を使う。
/// 通知を受ける非表示のウィンドウを UI スレッドで作るため、コールバックは UI スレッドで呼ばれる
/// （WinUI のディスパッチャーが同じスレッドで Win32 メッセージも配送している）。
/// エクスプローラーが再起動するとアイコンは消えるため、<c>TaskbarCreated</c> を受けたら登録し直す。
/// <c>TaskbarCreated</c> はトップレベルウィンドウへのブロードキャストで届くため、受け口のウィンドウは
/// メッセージ専用ウィンドウ（<c>HWND_MESSAGE</c>）にしない（メッセージ専用ウィンドウにはブロードキャストが届かない）。
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    private const string WindowClassName = "Calendar.TrayIcon";
    private const uint IconId = 1;
    private const uint CallbackMessage = 0x8000 + 1; // WM_APP + 1

    private const uint NimAdd = 0;
    private const uint NimModify = 1;
    private const uint NimDelete = 2;
    private const uint NimSetVersion = 4;
    private const uint NifMessage = 0x01;
    private const uint NifIcon = 0x02;
    private const uint NifTip = 0x04;
    private const uint NifShowTip = 0x80;
    private const uint NotifyIconVersion4 = 4;

    private const uint NinSelect = 0x0400;
    private const uint NinKeySelect = 0x0401;
    private const uint WmContextMenu = 0x007B;
    private const uint WmSettingChange = 0x001A;
    private const uint WmThemeChanged = 0x031A;

    private const uint MenuOpenMain = 1;
    private const uint MenuExit = 2;

    /// <summary>
    /// ウィンドウクラスのプロシージャ。クラスはプロセスで 1 度しか登録できず、設定で常駐を切り替えると
    /// 2 つ目以降の <see cref="TrayIcon"/> も同じプロシージャで動く。そのためインスタンスに結び付けず、
    /// 受け取ったウィンドウに対応するインスタンスへ渡す（<see cref="Instances"/>）。
    /// 静的フィールドで保持し、GC に回収させない。
    /// </summary>
    private static readonly WndProcDelegate ClassWndProc = DispatchWndProc;

    /// <summary>生きているアイコンのウィンドウと、その持ち主。UI スレッドからだけ触る。</summary>
    private static readonly Dictionary<IntPtr, TrayIcon> Instances = new();

    private readonly IntPtr _hwnd;
    private IntPtr _icon;
    private string? _iconFile;
    private int _iconSize;
    private readonly uint _taskbarCreated;
    private bool _disposed;

    public TrayIcon(string tooltip)
    {
        Tooltip = tooltip;
        var instance = GetModuleHandle(null);

        var windowClass = new WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(ClassWndProc),
            hInstance = instance,
            lpszClassName = WindowClassName,
        };

        // 2 回目以降（設定で常駐を切り替えた場合）は登録済みのため失敗するが、
        // プロシージャはインスタンスに依存しないため、そのまま使える。
        RegisterClassEx(ref windowClass);

        // 表示しないトップレベルウィンドウ（WS_VISIBLE なし）。Alt+Tab に出ないようツールウィンドウにする。
        // HWND_MESSAGE の子にすると TaskbarCreated のブロードキャストを受け取れず、
        // エクスプローラーの再起動後にアイコンが戻らない。
        _hwnd = CreateWindowEx(0x00000080 /* WS_EX_TOOLWINDOW */, WindowClassName, string.Empty,
            0x80000000 /* WS_POPUP */, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
        Instances[_hwnd] = this;
        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");

        // 管理者として実行された場合でも、権限の低いエクスプローラーからの TaskbarCreated を受け取る（UIPI）。
        if (_taskbarCreated != 0)
        {
            ChangeWindowMessageFilterEx(_hwnd, _taskbarCreated, 1 /* MSGFLT_ALLOW */, IntPtr.Zero);
        }

        Register();
    }

    public string Tooltip { get; }

    /// <summary>アイコンが左クリック（またはキーボードで選択）された。引数はアイコン付近の画面座標（物理ピクセル）。</summary>
    public event Action<int, int>? Clicked;

    public event Action? OpenMainRequested;

    public event Action? ExitRequested;

    private void Register()
    {
        UpdateIcon(registered: false);
        var data = CreateData();
        data.uFlags = NifMessage | NifIcon | NifTip | NifShowTip;
        Shell_NotifyIcon(NimAdd, ref data);

        // バージョン 4 にすると、クリックが NIN_SELECT で届き、座標が wParam に入る。
        data.uVersion = NotifyIconVersion4;
        Shell_NotifyIcon(NimSetVersion, ref data);
    }

    // Windows のカスタム配色では、タスクバーとアプリの明暗を別々に選べる。判断は Core の TrayIconFiles。
    private string GetIconFile()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return TrayIconFiles.Choose(key?.GetValue("SystemUsesLightTheme"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return _iconFile ?? TrayIconFiles.Fallback;
        }
    }

    private void UpdateIcon(bool registered)
    {
        var file = GetIconFile();
        var size = GetSystemMetrics(49 /* SM_CXSMICON */);
        if (file == _iconFile && size == _iconSize)
        {
            return;
        }

        IntPtr Load(string name) => LoadImage(IntPtr.Zero,
            Path.Combine(AppContext.BaseDirectory, "Assets", name),
            1 /* IMAGE_ICON */, size, size, 0x10 /* LR_LOADFROMFILE */);

        var icon = Load(file);
        if (icon == IntPtr.Zero && _icon == IntPtr.Zero)
        {
            file = TrayIconFiles.Fallback;
            icon = Load(file);
        }
        if (icon == IntPtr.Zero)
        {
            return;
        }

        if (registered)
        {
            var data = CreateData();
            data.uFlags = NifIcon;
            data.hIcon = icon;
            if (!Shell_NotifyIcon(NimModify, ref data))
            {
                DestroyIcon(icon);
                return;
            }
        }

        if (_icon != IntPtr.Zero)
        {
            DestroyIcon(_icon);
        }
        _icon = icon;
        _iconFile = file;
        _iconSize = size;
    }

    private NOTIFYICONDATA CreateData() => new()
    {
        cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = _hwnd,
        uID = IconId,
        uCallbackMessage = CallbackMessage,
        hIcon = _icon,
        szTip = Tooltip,
        szInfo = string.Empty,
        szInfoTitle = string.Empty,
    };

    /// <summary>
    /// クラス共通のプロシージャ。ウィンドウの持ち主へ渡す。持ち主が決まる前（<c>CreateWindowEx</c> の最中）や
    /// 破棄後のメッセージは既定の処理に任せる。
    /// </summary>
    private static IntPtr DispatchWndProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam) =>
        Instances.TryGetValue(hwnd, out var owner)
            ? owner.WndProc(hwnd, message, wParam, lParam)
            : DefWindowProc(hwnd, message, wParam, lParam);

    private IntPtr WndProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (message == CallbackMessage)
        {
            var kind = (uint)(lParam.ToInt64() & 0xFFFF);
            var x = (short)(wParam.ToInt64() & 0xFFFF);
            var y = (short)((wParam.ToInt64() >> 16) & 0xFFFF);
            switch (kind)
            {
                case NinSelect:
                case NinKeySelect:
                    Clicked?.Invoke(x, y);
                    break;
                case WmContextMenu:
                    ShowMenu(x, y);
                    break;
            }

            return IntPtr.Zero;
        }

        if (message is WmSettingChange or WmThemeChanged)
        {
            UpdateIcon(registered: true);
        }

        if (message == _taskbarCreated && _taskbarCreated != 0)
        {
            Register();
            return IntPtr.Zero;
        }

        return DefWindowProc(hwnd, message, wParam, lParam);
    }

    /// <summary>右クリックのメニュー。WinUI のフライアウトはウィンドウが要るため Win32 のメニューを使う。</summary>
    private void ShowMenu(int x, int y)
    {
        var menu = CreatePopupMenu();
        try
        {
            AppendMenu(menu, 0 /* MF_STRING */, MenuOpenMain, "メインウィンドウを開く");
            AppendMenu(menu, 0x800 /* MF_SEPARATOR */, 0, null);
            AppendMenu(menu, 0, MenuExit, "終了");

            // 前面にしないと、メニューの外をクリックしても閉じない。
            SetForegroundWindow(_hwnd);
            var command = TrackPopupMenuEx(menu, 0x0100 /* TPM_RETURNCMD */ | 0x0002 /* TPM_RIGHTBUTTON */,
                x, y, _hwnd, IntPtr.Zero);
            PostMessage(_hwnd, 0 /* WM_NULL */, IntPtr.Zero, IntPtr.Zero);

            switch (command)
            {
                case MenuOpenMain:
                    OpenMainRequested?.Invoke();
                    break;
                case MenuExit:
                    ExitRequested?.Invoke();
                    break;
            }
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    /// <summary>
    /// アイコンが隠れたインジケーター（タスクバーの「^」で開く一覧）から押されたとき、その一覧の範囲を返す。
    /// タスクバー上のアイコンから押されたときは null。
    /// </summary>
    /// <param name="x">押されたアイコンの位置（物理ピクセル）。</param>
    /// <param name="y">押されたアイコンの位置（物理ピクセル）。</param>
    /// <param name="scale">表示倍率。一覧が見つからないときの推定に使う。</param>
    /// <param name="workBottom">作業領域の下端。一覧が見つからないときの推定に使う。</param>
    public static Calendar.Core.Services.PixelRect? FindOverflowArea(int x, int y, double scale, int workBottom)
    {
        var taskbar = FindWindow("Shell_TrayWnd", null);
        if (taskbar != IntPtr.Zero && GetWindowRect(taskbar, out var bar) &&
            x >= bar.Left && x < bar.Right && y >= bar.Top && y < bar.Bottom)
        {
            return null;
        }

        // 一覧のウィンドウは開いている間だけ存在する。Windows 11 と 10 でクラス名が異なる。
        foreach (var className in new[] { "TopLevelWindowForOverflowXamlIsland", "NotifyIconOverflowWindow" })
        {
            var overflow = FindWindow(className, null);
            if (overflow != IntPtr.Zero && IsWindowVisible(overflow) && GetWindowRect(overflow, out var r) &&
                x >= r.Left && x < r.Right && y >= r.Top && y < r.Bottom)
            {
                return new Calendar.Core.Services.PixelRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
            }
        }

        // 一覧が見つからない（閉じた直後など）。一覧はアイコンの周りからタスクバーまでに開くため、その範囲を避ける。
        var reach = (int)Math.Round(160 * scale);
        var top = y - reach;
        return new Calendar.Core.Services.PixelRect(x - reach, top, reach * 2, Math.Max(reach * 2, workBottom - top));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var data = CreateData();
        Shell_NotifyIcon(NimDelete, ref data);
        Instances.Remove(_hwnd);
        DestroyWindow(_hwnd);
        if (_icon != IntPtr.Zero)
        {
            DestroyIcon(_icon);
        }
    }

    // ------------------------------------------------------------ Win32

    private delegate IntPtr WndProcDelegate(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(uint message, ref NOTIFYICONDATA data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassEx(ref WNDCLASSEX windowClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(uint exStyle, string className, string windowName, uint style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DefWindowProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);

    [DllImport("user32.dll")]
    private static extern bool ChangeWindowMessageFilterEx(IntPtr hwnd, uint message, uint action, IntPtr changeFilterStruct);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? moduleName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadImage(IntPtr instance, string name, uint type, int cx, int cy, uint load);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenu(IntPtr menu, uint flags, uint id, string? text);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr menu);

    [DllImport("user32.dll")]
    private static extern uint TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr hwnd, IntPtr parameters);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string? windowName);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
}
