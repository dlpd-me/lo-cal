namespace Calendar.Core.Services;

/// <summary>設定画面で選べるアプリのアイコン 1 種類。</summary>
/// <param name="Id">設定に保存する ID。</param>
/// <param name="Name">設定画面に出す表示名。</param>
/// <param name="FileName">出力の <c>Assets</c> フォルダにあるファイル名。</param>
/// <param name="AppUserModelId">このアイコンを選んだときにウィンドウへ付ける AppUserModelID（<see cref="AppIcons"/> を参照）。</param>
public sealed record AppIconOption(string Id, string Name, string FileName, string AppUserModelId);

/// <summary>
/// ウィンドウ（タイトルバー・Alt+Tab・起動中のタスクバー）に使うアイコンの選択肢。
///
/// 実行時に差し替えられるのは、アプリが自分で読み込んで設定するウィンドウのアイコンと、
/// 起動中のタスクバーのボタン・これからピン留めするときのアイコン（AppUserModelID と RelaunchIconResource）。
/// exe に埋め込んだアイコン（エクスプローラー・ショートカット）と、すでにピン留めしたアイコンは変わらない。
///
/// タスクバーは、AppUserModelID が同じショートカット（スタートメニューや、ピン留めしたときに Windows が作る
/// 隠れたショートカット）があると、そのアイコンでボタンを描き、ウィンドウ側のアイコンを見ない。
/// そのため AppUserModelID をアイコンごとに分け、選んだアイコンの ID のショートカットだけが効くようにする。
/// 通知領域は Windows の明暗に合わせた線画を使い、ここでの選択とは別に決まる。
/// </summary>
public static class AppIcons
{
    /// <summary>
    /// 既定のアイコン（Lo-Cal ライト）の AppUserModelID。プロセスの ID と、インストーラーのショートカット
    /// （<c>installer/Calendar.iss</c> の <c>AppUserModelID</c>、アイコンも Lo-Cal ライト）にも使う。
    /// ほかのアイコンはこの ID に接尾辞を付ける。変えると既存のピン留めと別のアプリ扱いになるので、変えない。
    /// </summary>
    public const string AppUserModelId = "dlpd.me.LoCal.Calendar";

    /// <summary>
    /// ピン留めのアイコン（<c>System.AppUserModel.RelaunchIconResource</c>）に入れる値。
    /// .ico ファイルはパスと、先頭のアイコンを表す <c>0</c>（リソース ID の <c>-</c> は付けない）で指す。
    /// </summary>
    public static string RelaunchIconResource(string iconPath) => $"{iconPath},0";

    /// <summary>ピン留めから起動するコマンド（<c>System.AppUserModel.RelaunchCommand</c>）。パスは空白に備えて引用符で囲む。</summary>
    public static string RelaunchCommand(string exePath) => $"\"{exePath}\"";

    public const string DefaultId = "lo-cal-light";

    public static AppIconOption Default => All[0];

    public static IReadOnlyList<AppIconOption> All { get; } = new[]
    {
        // 既定は灰紫。紫は exe に埋め込んだアイコンと同じ図案。
        // 既定の ID は、これまでのピン留め・インストーラーのショートカットとつながるよう AppUserModelId のまま。
        new AppIconOption(DefaultId, "Lo-Cal ライト", "calendar-mist.ico", AppUserModelId),
        new AppIconOption("lo-cal-dark", "Lo-Cal ダーク", "calendar.ico", AppUserModelId + ".Dark"),
    };

    /// <summary>ID から選択肢を引く。未知の ID や null は既定へ落とす。</summary>
    public static AppIconOption Resolve(string? id)
    {
        if (!string.IsNullOrWhiteSpace(id))
        {
            foreach (var option in All)
            {
                if (string.Equals(option.Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    return option;
                }
            }
        }

        return Default;
    }

    /// <summary>
    /// 読み込むアイコンファイルのパスを求める。選んだファイルが無ければ既定、ほかの選択肢の順に探し、
    /// どれも無ければ null（アイコンを設定しない）を返す。
    /// </summary>
    /// <param name="id">設定の ID。</param>
    /// <param name="assetsDirectory">アイコンを置いたフォルダ（出力の <c>Assets</c>）。</param>
    /// <param name="fileExists">ファイルの存在確認。テストで差し替える。</param>
    public static string? ResolvePath(string? id, string assetsDirectory, Func<string, bool>? fileExists = null) =>
        ResolveAvailable(id, assetsDirectory, fileExists)?.Path;

    /// <summary>
    /// <see cref="ResolvePath"/> と同じ順でファイルを探し、見つかった選択肢とパスを返す。
    /// ウィンドウの AppUserModelID は、実際に表示するアイコンの選択肢のものを使う。
    /// </summary>
    public static (AppIconOption Option, string Path)? ResolveAvailable(
        string? id, string assetsDirectory, Func<string, bool>? fileExists = null)
    {
        fileExists ??= File.Exists;
        foreach (var option in All.Prepend(Resolve(id)).Distinct())
        {
            var path = System.IO.Path.Combine(assetsDirectory, option.FileName);
            if (fileExists(path))
            {
                return (option, path);
            }
        }

        return null;
    }
}
