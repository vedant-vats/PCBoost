using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PCBoost.Core;

namespace PCBoost.App;

public partial class App : Application
{
    static Mutex? _singleInstance;

    public static MainWindow Window { get; private set; } = null!;
    public static StateStore Store { get; private set; } = null!;
    public static ISystemSettings Settings { get; private set; } = null!;
    public static ChangeService Changes { get; private set; } = null!;

    // Debug builds can swap these for harmless versions. See Sandbox.cs.
    public static Func<IReadOnlyList<CleanItem>> CleanItems { get; set; } = Cleaning.Items;
    public static Func<CleanItem, CleanOutcome> RunClean { get; set; } = Cleaning.Run;
    public static Func<IEnumerable<string>, IReadOnlyList<string>> CloseRunningApps { get; set; } = CloseApps.Close;
    public static Func<bool?> IntegrityRunning { get; set; } = SystemInfo.MemoryIntegrityRunning;

    /// <summary>Set while files are being removed, so closing the window doesn't cut it short.</summary>
    public static bool Busy { get; set; }

    public App()
    {
#if DEBUG
        if (Sandbox.Theme is { } theme) RequestedTheme = theme;
#endif
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var name = "PCBoost-SingleInstance";
#if DEBUG
        if (Sandbox.Folder is not null) name += Environment.ProcessId;
#endif
        _singleInstance = new Mutex(true, name, out var first);
        if (!first) { Exit(); return; }

        string? problem = null;
        try
        {
#if DEBUG
            if (Sandbox.Folder is not null) (Store, Settings) = Sandbox.Create();
#endif
            Store ??= StateStore.OpenProtected();
            Settings ??= new WindowsSettings(new WindowsRegistry(), a => Commands.Run("powercfg.exe", a), SystemInfo.OnAcPower, () => IntegrityRunning());
            Changes = new(Store, Settings);
            Changes.ImportLegacyBackup();
        }
        catch (Exception e) { problem = e.Message; }

        Window = new MainWindow(problem);
        Window.Activate();
    }

    public static async Task<bool> Confirm(XamlRoot root, string title, object content, string action)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Style = (Style)Current.Resources["DefaultContentDialogStyle"],
            Title = title,
            Content = content is string s ? new TextBlock { Text = s, TextWrapping = TextWrapping.Wrap } : content,
            PrimaryButtonText = action,
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }
}

public static class Format
{
    public static string Bytes(long bytes)
    {
        const double gb = 1024d * 1024 * 1024, mb = 1024d * 1024;
        return bytes >= gb ? $"{bytes / gb:N1} GB" : bytes >= mb ? $"{bytes / mb:N0} MB" : bytes > 0 ? "Less than 1 MB" : "0 MB";
    }

    public static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;
}
