#if DEBUG
using Microsoft.UI.Xaml;
using PCBoost.Core;
using PCBoost.Tests;

namespace PCBoost.App;

/// <summary>
/// Debug builds only. "PCBoost.exe --sandbox C:\some\folder" runs the app on pretend settings and only cleans
/// inside that folder. "--theme dark" or "--theme light" overrides the system theme.
/// </summary>
static class Sandbox
{
    public static string? Folder => Argument("--sandbox");
    public static ApplicationTheme? Theme => Argument("--theme") switch
    {
        "dark" => ApplicationTheme.Dark,
        "light" => ApplicationTheme.Light,
        _ => null,
    };

    static string? Argument(string name)
    {
        var args = Environment.GetCommandLineArgs();
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    public static (StateStore, ISystemSettings) Create()
    {
        var root = Path.GetFullPath(Folder!);
        var registry = new FakeRegistry();
        var settings = new WindowsSettings(registry, new FakePowercfg(registry).Run, () => true, () => null);
        settings.Turn(SettingId.MemoryIntegrity, true);

        App.CleanItems = () =>
        [
            .. Cleaning.Items().Select(i => i with
            {
                Folders = [.. i.Folders.Select(f => Path.Combine(root, "files", Path.GetRelativePath(Path.GetPathRoot(f)!, f)))],
            }),
        ];
        App.RunClean = item =>
        {
            Thread.Sleep(600);
            return item.Action == CleanAction.Folders ? Cleaning.Run(item) : new(0, "Skipped in the sandbox");
        };
        App.IntegrityRunning = () => settings.IsOn(SettingId.MemoryIntegrity);
        App.CloseRunningApps = names => [.. names.Take(2)];
        return (new StateStore(Path.Combine(root, "state")), settings);
    }
}
#endif
