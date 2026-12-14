namespace Calendar.Core.Services;

/// <summary>
/// Windows のスタートアップ（サインイン時の自動起動）の登録先。
/// 実体は <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c> と、
/// タスク マネージャーで無効にされたかを記録する <c>...\Explorer\StartupApproved\Run</c>。
/// レジストリに触れる実装はアプリ側に置き、判断は <see cref="StartupRegistration"/> で行う（テストのため）。
/// </summary>
public interface IStartupStore
{
    /// <summary>登録されているコマンドライン。無ければ null。</summary>
    string? GetCommand(string name);

    void SetCommand(string name, string command);

    void RemoveCommand(string name);

    /// <summary>利用者がタスク マネージャー等でスタートアップを無効にしているか。</summary>
    bool IsDisabledByUser(string name);

    /// <summary>タスク マネージャー等で無効にされた記録を消し、登録どおり起動されるようにする。</summary>
    void ClearDisabledByUser(string name);
}

/// <summary>
/// スタートアップ起動の設定（設定画面のオン／オフ）。
///
/// 状態は設定ファイルに持たず、レジストリの登録を正とする。設定ファイルに持つと、
/// タスク マネージャーでの変更やアンインストールで実際の登録と食い違うため。
/// </summary>
public sealed class StartupRegistration
{
    /// <summary>Run キーの値の名前。</summary>
    public const string ValueName = "Lo-Cal";

    private readonly IStartupStore _store;

    /// <param name="store">登録先。</param>
    /// <param name="executablePath">起動する exe のフルパス（実行中の exe）。</param>
    public StartupRegistration(IStartupStore store, string executablePath)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        _store = store;
        Command = Quote(executablePath);
    }

    /// <summary>登録するコマンドライン。パスに空白があっても動くよう引用符で囲む。</summary>
    public string Command { get; }

    /// <summary>
    /// この exe がサインイン時に起動されるか。登録が別の場所の exe を指している場合
    /// （移動・別の展開先）や、タスク マネージャーで無効にされている場合はオフとみなす。
    /// </summary>
    public bool IsEnabled =>
        _store.GetCommand(ValueName) is { } registered &&
        string.Equals(Normalize(registered), Command, StringComparison.OrdinalIgnoreCase) &&
        !_store.IsDisabledByUser(ValueName);

    /// <summary>
    /// オンにするとこの exe を登録し、タスク マネージャーで無効にされた記録も消す
    /// （アプリの設定でオンにしたのに起動されない、を防ぐ）。オフにすると登録を消す。
    /// </summary>
    public void SetEnabled(bool enabled)
    {
        if (enabled)
        {
            _store.SetCommand(ValueName, Command);
            _store.ClearDisabledByUser(ValueName);
        }
        else
        {
            _store.RemoveCommand(ValueName);
        }
    }

    private static string Quote(string path)
    {
        var trimmed = path.Trim().Trim('"');
        return $"\"{trimmed}\"";
    }

    /// <summary>引用符の有無だけが違う登録を同じものとして扱う。</summary>
    private static string Normalize(string command)
    {
        var trimmed = command.Trim();
        return trimmed.StartsWith('"') ? trimmed : Quote(trimmed);
    }
}
