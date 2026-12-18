using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PCBoost.Core;

namespace PCBoost.App.Pages;

public sealed class HistoryRow(Change change)
{
    public object Id => change.Id;
    public string Title => change.Summary;
    public string UndoName => $"Undo: {change.Summary}";
    public Visibility UndoVisibility => Format.Show(change.CanRevert);
    public string Detail => Time(change.Time) + (change switch
    {
        { RevertedAt: { } at } => $". Undone {Time(at)}",
        { Kind: ChangeKind.Clean } => ". Deleted files can't be restored",
        { Kind: ChangeKind.CloseApps } => ". Open the apps again to use them",
        _ => "",
    });
    public string Glyph => change switch
    {
        { Kind: ChangeKind.Clean } => "\uEA99",
        { Kind: ChangeKind.CloseApps } => "\uE8BB",
        { Setting: SettingId.PowerPlan } => "\uE945",
        { Setting: SettingId.GameMode } => "\uE7FC",
        { Setting: SettingId.GpuScheduling } => "\uE9F5",
        _ => "\uEA18",
    };

    static string Time(DateTimeOffset t) => t.LocalDateTime.ToString("g");
}

public sealed partial class HistoryPage : Page
{
    public HistoryPage() => InitializeComponent();

    async void OnLoaded(object sender, RoutedEventArgs e)
    {
        LoadBar.Message = App.Store.LoadProblem ?? "";
        LoadBar.IsOpen = App.Store.LoadProblem is not null;
        await Refresh();
    }

    async Task Refresh()
    {
        var changes = App.Changes.Changes;
        List.ItemsSource = changes.Select(c => new HistoryRow(c)).ToList();
        EmptyPanel.Visibility = Format.Show(changes.Count == 0);
        UndoAllButton.Visibility = Format.Show(changes.Any(c => c.CanRevert));
        try
        {
            var boot = SystemInfo.BootTime;
            RestartBar.IsOpen = await Task.Run(() =>
                App.Changes.NeedsRestart(SettingId.GpuScheduling, boot) || App.Changes.NeedsRestart(SettingId.MemoryIntegrity, boot));
        }
        catch (Exception ex) { Fail(ex.Message); }
    }

    async void Undo(object sender, RoutedEventArgs e)
    {
        var id = (Guid)((Button)sender).Tag;
        await Work(() => { App.Changes.Revert(id); return Array.Empty<string>(); });
    }

    async void UndoAll(object sender, RoutedEventArgs e)
    {
        if (await App.Confirm(XamlRoot, "Undo all settings?", "Every setting PCBoost changed goes back to its original value. Deleted files can't be restored.", "Undo all"))
            await Work(App.Changes.UndoAll);
    }

    async Task Work(Func<IReadOnlyList<string>> action)
    {
        MessageBar.IsOpen = false;
        IsEnabled = false;
        try
        {
            var problems = await Task.Run(action);
            if (problems.Count > 0) Fail(string.Join(" ", problems));
        }
        catch (Exception ex) { Fail(ex.Message); }
        await Refresh();
        IsEnabled = true;
        // The button that was pressed may be gone, so keep keyboard focus on the page.
        Focus(FocusState.Programmatic);
    }

    void Fail(string message)
    {
        MessageBar.Severity = InfoBarSeverity.Error;
        MessageBar.Title = "Not everything was undone";
        MessageBar.Message = message;
        MessageBar.IsOpen = true;
    }
}
