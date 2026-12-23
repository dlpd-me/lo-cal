using System.Runtime.InteropServices;

namespace Calendar.App;

/// <summary>
/// ウィンドウのアイコン（タイトルバーの小アイコンと、Alt+Tab などの大アイコン）を、表示倍率に合った大きさで設定する。
///
/// <c>AppWindow.SetIcon(path)</c> は小アイコンにも大アイコン用（32px）のフレームを渡すため、100% 表示のタイトルバー（16px）では
/// 大きいフレームを縮めて描くことになり、線が潰れる。そこで .ico から <c>SM_CXSMICON</c> / <c>SM_CXICON</c> の大きさ
/// （ウィンドウの DPI での値）のフレームを <c>LoadImage</c> で読み、<c>WM_SETICON</c> で小・大を別々に設定する。
/// 別の倍率のモニターへ移ったとき（<c>WM_DPICHANGED</c>）は読み直す。そのためウィンドウをサブクラス化する。
/// </summary>
internal static class WindowIcons
{
    private const uint WmSetIcon = 0x0080;
    private const uint WmDpiChanged = 0x02E0;
    private const uint WmNcDestroy = 0x0082;
    private const int IconSmall = 0;
    private const int IconBig = 1;
    private const int SmCxIcon = 11;
    private const int SmCxSmIcon = 49;
    private const nuint SubclassId = 0x1C0;

    /// <summary>ウィンドウごとの .ico と読み込んだアイコン。UI スレッドからだけ触る。</summary>
    private static readonly Dictionary<IntPtr, State> States = new();

    /// <summary>サブクラスのプロシージャ。GC に回収させないよう静的に持つ。</summary>
    private static readonly SubclassProc Proc = OnMessage;

    private sealed class State
    {
        public required string Path { get; set; }

        public IntPtr Small;
        public IntPtr Big;
    }

    /// <summary><paramref name="hwnd"/> に <paramref name="iconPath"/> の .ico を、表示倍率に合った大きさで設定する。</summary>
    public static void Apply(IntPtr hwnd, string iconPath)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        if (!States.TryGetValue(hwnd, out var state))
        {
            state = new State { Path = iconPath };
            States[hwnd] = state;
            SetWindowSubclass(hwnd, Proc, SubclassId, IntPtr.Zero);
        }

        state.Path = iconPath;
        Load(hwnd, state);
    }

    private static void Load(IntPtr hwnd, State state)
    {
        var dpi = GetDpiForWindow(hwnd);
        if (dpi == 0)
        {
            dpi = 96;
        }

        var small = LoadIcon(state.Path, GetSystemMetricsForDpi(SmCxSmIcon, dpi));
        var big = LoadIcon(state.Path, GetSystemMetricsForDpi(SmCxIcon, dpi));
        if (small == IntPtr.Zero || big == IntPtr.Zero)
        {
            // 読めなければ AppWindow.SetIcon で設定済みのアイコンのまま使う。
            Destroy(small);
            Destroy(big);
            return;
        }

        SendMessage(hwnd, WmSetIcon, IconSmall, small);
        SendMessage(hwnd, WmSetIcon, IconBig, big);

        // 差し替えた後で、前に読んだアイコンを捨てる（使用中のアイコンは破棄しない）。
        Destroy(state.Small);
        Destroy(state.Big);
        state.Small = small;
        state.Big = big;
    }

    private static IntPtr LoadIcon(string path, int size) =>
        size <= 0 ? IntPtr.Zero : LoadImage(IntPtr.Zero, path, 1 /* IMAGE_ICON */, size, size, 0x10 /* LR_LOADFROMFILE */);

    private static void Destroy(IntPtr icon)
    {
        if (icon != IntPtr.Zero)
        {
            DestroyIcon(icon);
        }
    }

    private static IntPtr OnMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, nuint id, IntPtr data)
    {
        if (message == WmDpiChanged && States.TryGetValue(hwnd, out var state))
        {
            var result = DefSubclassProc(hwnd, message, wParam, lParam);
            Load(hwnd, state);
            return result;
        }

        if (message == WmNcDestroy)
        {
            RemoveWindowSubclass(hwnd, Proc, SubclassId);
            if (States.Remove(hwnd, out var closed))
            {
                Destroy(closed.Small);
                Destroy(closed.Big);
            }
        }

        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    private delegate IntPtr SubclassProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, nuint id, IntPtr data);

    [DllImport("comctl32.dll")]
    private static extern bool SetWindowSubclass(IntPtr hwnd, SubclassProc proc, nuint id, IntPtr data);

    [DllImport("comctl32.dll")]
    private static extern bool RemoveWindowSubclass(IntPtr hwnd, SubclassProc proc, nuint id);

    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hwnd, uint message, nint wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadImage(IntPtr instance, string name, uint type, int cx, int cy, uint load);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetricsForDpi(int index, uint dpi);
}
