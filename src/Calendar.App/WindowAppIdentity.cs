using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Calendar.Core.Services;

namespace Calendar.App;

/// <summary>
/// ウィンドウに AppUserModelID とピン留めの情報（起動コマンド・表示名・アイコン）を付ける。
///
/// タスクバーにピン留めしたアイコンは、ピン留めした時点のショートカットのアイコンで固定され、
/// 何もしなければ exe に埋め込んだアイコンになる。ウィンドウに明示的な AppUserModelID と
/// <c>System.AppUserModel.RelaunchIconResource</c> を設定しておくと、これからピン留めしたときに
/// 設定で選んだアイコンが使われる（Microsoft の公式な方法）。
/// RelaunchIconResource は明示的な AppUserModelID を持つウィンドウでしか使われないため、ID も同時に設定する。
///
/// 起動中のタスクバーのボタンも、同じ ID のショートカット（スタートメニューや、ピン留めしたときに Windows が
/// 作る隠れたショートカット）があればそのアイコンで、無ければ RelaunchIconResource で描かれ、WM_SETICON は見られない。
/// そこで ID をアイコンごとに分け（<see cref="AppIconOption.AppUserModelId"/>）、切り替えたら ID ごと付け替える。
/// ID が変わるとタスクバーはボタンを登録し直し、新しい ID に合うアイコンを読む。
/// </summary>
internal static partial class WindowAppIdentity
{
    private static readonly Guid AppUserModelFormat = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");
    private static readonly PropertyKey RelaunchCommandKey = new(AppUserModelFormat, 2);
    private static readonly PropertyKey RelaunchIconResourceKey = new(AppUserModelFormat, 3);
    private static readonly PropertyKey RelaunchDisplayNameKey = new(AppUserModelFormat, 4);
    private static readonly PropertyKey IdKey = new(AppUserModelFormat, 5);

    /// <summary>
    /// プロセス全体の AppUserModelID。ウィンドウを作る前に、起動時に選ばれているアイコンの ID で呼ぶ。
    /// 自分で ID を付けないウィンドウ（あれば）も、メインウィンドウと同じグループにまとめるため。
    /// 起動後にアイコンを切り替えても、プロセスの ID は変えない（各ウィンドウの ID が優先される）。
    /// </summary>
    public static void ApplyToProcess(string appUserModelId)
    {
        try
        {
            SetCurrentProcessExplicitAppUserModelID(appUserModelId);
        }
        catch (Exception)
        {
            // タスクバーのまとまり方だけの問題なので、失敗しても起動は続ける。
        }
    }

    /// <summary>
    /// ウィンドウに ID とピン留めの情報を設定する。アイコンのパスが無ければ ID と起動コマンドだけ。
    /// </summary>
    /// <param name="hwnd">対象のウィンドウ。</param>
    /// <param name="iconPath">表示するアイコンのパス。</param>
    /// <param name="appUserModelId">そのアイコンの選択肢の AppUserModelID。</param>
    public static void Apply(IntPtr hwnd, string? iconPath, string appUserModelId)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        try
        {
            var iid = typeof(IPropertyStore).GUID;
            if (SHGetPropertyStoreForWindow(hwnd, ref iid, out var store) != 0 || store is null)
            {
                return;
            }

            try
            {
                // ピン留めの情報を先に入れ、ID は最後に書く。タスクバーは ID が変わった時点でウィンドウの情報を
                // 読み直すため、ID を先に書くと、古いアイコンや起動コマンドのまま読まれることがある
                // （System.AppUserModel.ID の仕様）。
                var exe = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exe))
                {
                    SetString(store, RelaunchCommandKey, AppIcons.RelaunchCommand(exe));
                    SetString(store, RelaunchDisplayNameKey, "Calendar");
                }

                if (!string.IsNullOrEmpty(iconPath))
                {
                    SetString(store, RelaunchIconResourceKey, AppIcons.RelaunchIconResource(iconPath));
                }

                SetString(store, IdKey, appUserModelId);
                store.Commit();
            }
            finally
            {
                ((ComObject)(object)store).FinalRelease();
            }
        }
        catch (Exception)
        {
            // ピン留めの見た目だけの問題なので、失敗しても処理を続ける。
        }
    }

    private static void SetString(IPropertyStore store, PropertyKey key, string value)
    {
        var variant = new PropVariant { vt = 31 /* VT_LPWSTR */, pointer = Marshal.StringToCoTaskMemUni(value) };
        try
        {
            store.SetValue(ref key, ref variant);
        }
        finally
        {
            PropVariantClear(ref variant);
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    internal readonly struct PropertyKey(Guid formatId, uint propertyId)
    {
        public readonly Guid FormatId = formatId;
        public readonly uint PropertyId = propertyId;
    }

    /// <summary>PROPVARIANT（x64 で 24 バイト）。文字列（VT_LPWSTR）だけを使う。</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct PropVariant
    {
        public ushort vt;
        public ushort reserved1;
        public ushort reserved2;
        public ushort reserved3;
        public IntPtr pointer;
        public IntPtr padding;
    }

    /// <summary>
    /// トリミングした発行物では、実行時に組み立てる COM 相互運用（ComImport）が使えないため、ソース生成を使う。
    /// </summary>
    [GeneratedComInterface]
    [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    internal partial interface IPropertyStore
    {
        void GetCount(out uint count);

        void GetAt(uint index, out PropertyKey key);

        void GetValue(ref PropertyKey key, out PropVariant value);

        void SetValue(ref PropertyKey key, ref PropVariant value);

        void Commit();
    }

    [LibraryImport("shell32.dll")]
    private static partial int SHGetPropertyStoreForWindow(
        IntPtr hwnd, ref Guid iid,
        // 使い終わったらすぐ解放できるよう、共有しない実体で受け取る。
        [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IPropertyStore>))] out IPropertyStore? store);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SetCurrentProcessExplicitAppUserModelID(string appId);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant variant);
}
