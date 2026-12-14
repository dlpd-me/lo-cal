using Calendar.Core.Services;
using Microsoft.Win32;

namespace Calendar.App;

/// <summary>
/// スタートアップ起動の登録先（現在のユーザーのレジストリ）。管理者権限は要らない。
/// アンインストール時はインストーラーが同じ値を消す（<c>installer/Calendar.iss</c> の [Registry]）。
/// </summary>
internal sealed class RegistryStartupStore : IStartupStore
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>タスク マネージャーの「スタートアップ アプリ」で有効・無効を切り替えた記録。</summary>
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    public static StartupRegistration CreateRegistration() =>
        new(new RegistryStartupStore(), Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "Calendar.exe"));

    public string? GetCommand(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(name) as string;
    }

    public void SetCommand(string name, string command)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        key.SetValue(name, command, RegistryValueKind.String);
    }

    public void RemoveCommand(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }

    /// <summary>先頭のバイトが奇数（03 など）なら無効。偶数（02 など）や記録なしは有効。</summary>
    public bool IsDisabledByUser(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(ApprovedKey);
        return key?.GetValue(name) is byte[] { Length: > 0 } state && (state[0] & 1) == 1;
    }

    public void ClearDisabledByUser(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(ApprovedKey, writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }
}
