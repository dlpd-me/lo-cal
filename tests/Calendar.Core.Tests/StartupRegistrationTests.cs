using Calendar.Core.Services;
using Xunit;

namespace Calendar.Core.Tests;

public class StartupRegistrationTests
{
    private const string Exe = @"C:\Users\me\AppData\Local\Programs\Calendar\Calendar.exe";

    private sealed class FakeStore : IStartupStore
    {
        public Dictionary<string, string> Commands { get; } = new();

        public HashSet<string> Disabled { get; } = new();

        public string? GetCommand(string name) => Commands.GetValueOrDefault(name);

        public void SetCommand(string name, string command) => Commands[name] = command;

        public void RemoveCommand(string name) => Commands.Remove(name);

        public bool IsDisabledByUser(string name) => Disabled.Contains(name);

        public void ClearDisabledByUser(string name) => Disabled.Remove(name);
    }

    [Fact]
    public void 未登録ならオフ()
    {
        var registration = new StartupRegistration(new FakeStore(), Exe);

        Assert.False(registration.IsEnabled);
    }

    [Fact]
    public void オンにすると実行中の_exe_を引用符付きで登録する()
    {
        var store = new FakeStore();
        var registration = new StartupRegistration(store, Exe);

        registration.SetEnabled(true);

        Assert.Equal($"\"{Exe}\"", store.Commands[StartupRegistration.ValueName]);
        Assert.True(registration.IsEnabled);
    }

    [Fact]
    public void オフにすると登録を消す()
    {
        var store = new FakeStore();
        var registration = new StartupRegistration(store, Exe);
        registration.SetEnabled(true);

        registration.SetEnabled(false);

        Assert.False(store.Commands.ContainsKey(StartupRegistration.ValueName));
        Assert.False(registration.IsEnabled);
    }

    [Fact]
    public void 未登録のままオフにしても失敗しない()
    {
        var registration = new StartupRegistration(new FakeStore(), Exe);

        registration.SetEnabled(false);

        Assert.False(registration.IsEnabled);
    }

    [Fact]
    public void 別の場所の_exe_が登録されていればオフとみなし_オンで登録し直す()
    {
        var store = new FakeStore();
        store.Commands[StartupRegistration.ValueName] = "\"D:\\old\\Calendar.exe\"";
        var registration = new StartupRegistration(store, Exe);

        Assert.False(registration.IsEnabled);

        registration.SetEnabled(true);

        Assert.Equal($"\"{Exe}\"", store.Commands[StartupRegistration.ValueName]);
        Assert.True(registration.IsEnabled);
    }

    [Fact]
    public void 引用符なしや大文字小文字の違いは同じ登録とみなす()
    {
        var store = new FakeStore();
        store.Commands[StartupRegistration.ValueName] = Exe.ToUpperInvariant();
        var registration = new StartupRegistration(store, Exe);

        Assert.True(registration.IsEnabled);
    }

    [Fact]
    public void タスクマネージャーで無効にされていればオフとみなす()
    {
        var store = new FakeStore();
        var registration = new StartupRegistration(store, Exe);
        registration.SetEnabled(true);
        store.Disabled.Add(StartupRegistration.ValueName);

        Assert.False(registration.IsEnabled);
    }

    [Fact]
    public void オンにするとタスクマネージャーで無効にされた記録も消す()
    {
        var store = new FakeStore();
        store.Disabled.Add(StartupRegistration.ValueName);
        var registration = new StartupRegistration(store, Exe);

        registration.SetEnabled(true);

        Assert.Empty(store.Disabled);
        Assert.True(registration.IsEnabled);
    }

    [Fact]
    public void パスの前後の空白や引用符は取り除いて登録する()
    {
        var store = new FakeStore();
        var registration = new StartupRegistration(store, $"  \"{Exe}\" ");

        Assert.Equal($"\"{Exe}\"", registration.Command);
    }
}
