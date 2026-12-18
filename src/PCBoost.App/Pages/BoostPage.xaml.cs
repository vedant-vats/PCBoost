using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PCBoost.Core;

namespace PCBoost.App.Pages;

public sealed partial class BoostPage : Page
{
    readonly Dictionary<SettingId, (ToggleSwitch Switch, Button Undo)> _rows;
    bool _refreshing;

    public BoostPage()
    {
        InitializeComponent();
        _rows = new()
        {
            [SettingId.PowerPlan] = (PowerPlanSwitch, PowerPlanUndo),
            [SettingId.GameMode] = (GameModeSwitch, GameModeUndo),
            [SettingId.GpuScheduling] = (GpuSchedulingSwitch, GpuSchedulingUndo),
            [SettingId.MemoryIntegrity] = (MemoryIntegritySwitch, MemoryIntegrityUndo),
        };
        ShowAppList();
    }

    async void OnLoaded(object sender, RoutedEventArgs e)
    {
        await Refresh();
        LoadingPanel.IsActive = false;
        Body.Visibility = Visibility.Visible;
    }

    static SettingId Id(object sender) => Enum.Parse<SettingId>((string)((FrameworkElement)sender).Tag);

    async void Toggled(object sender, RoutedEventArgs e)
    {
        if (_refreshing) return;
        var id = Id(sender);
        var on = ((ToggleSwitch)sender).IsOn;
        if (id == SettingId.MemoryIntegrity && !on && !await App.Confirm(XamlRoot, "Turn off Memory Integrity?",
                "Windows will have weaker protection against bad drivers and malware. You can undo this at any time. It takes effect after a restart.", "Turn off"))
        {
            await Refresh();
            return;
        }
        await Work(() => App.Changes.Set(id, on));
    }

    async void Undo(object sender, RoutedEventArgs e)
    {
        var id = Id(sender);
        await Work(() => App.Changes.Undo(id));
        _rows[id].Switch.Focus(FocusState.Programmatic); // the Undo button has gone
    }

    async void ApplyAll(object sender, RoutedEventArgs e)
    {
        var problems = new List<string>();
        IReadOnlyList<string> closed = [];
        await Work(() =>
        {
            foreach (var id in new[] { SettingId.PowerPlan, SettingId.GameMode, SettingId.GpuScheduling })
            {
                try { App.Changes.Set(id, true); }
                catch (Exception ex) { problems.Add($"{ChangeService.Name(id)}: {ex.Message}"); }
            }
            closed = CloseListedApps();
        });
        if (problems.Count > 0) Report(InfoBarSeverity.Error, "Some settings didn't change", string.Join(" ", problems));
        else if (!MessageBar.IsOpen) Report(InfoBarSeverity.Success, "Settings applied", Describe(closed));
    }

    async void CloseAppsNow(object sender, RoutedEventArgs e)
    {
        IReadOnlyList<string> closed = [];
        await Work(() => closed = CloseListedApps());
        if (!MessageBar.IsOpen) Report(InfoBarSeverity.Success, "Done", Describe(closed));
    }

    static IReadOnlyList<string> CloseListedApps()
    {
        var closed = App.CloseRunningApps(App.Store.State.AppsToClose.ToArray());
        if (closed.Count > 0) App.Changes.Record(ChangeKind.CloseApps, $"Closed {string.Join(", ", closed)}");
        return closed;
    }

    static string Describe(IReadOnlyList<string> closed) =>
        closed.Count == 0 ? "None of the apps on your list were running." : $"Closed {string.Join(", ", closed)}.";

    /// <summary>Runs a change off the UI thread with the controls locked, then shows what Windows now reports.</summary>
    async Task Work(Action action)
    {
        MessageBar.IsOpen = false;
        Enable(false);
        try { await Task.Run(action); }
        catch (Exception ex) { Report(InfoBarSeverity.Error, "That didn't work", ex.Message); }
        await Refresh();
        Enable(true);
    }

    void Enable(bool on)
    {
        foreach (var (toggle, undo) in _rows.Values) toggle.IsEnabled = undo.IsEnabled = on;
        ApplyButton.IsEnabled = CloseAppsButton.IsEnabled = on;
    }

    async Task Refresh()
    {
        try
        {
            var boot = SystemInfo.BootTime;
            var (state, restart) = await Task.Run(() => (
                _rows.Keys.ToDictionary(id => id, id => (On: App.Changes.IsOn(id), CanUndo: App.Changes.CanUndo(id))),
                App.Changes.NeedsRestart(SettingId.GpuScheduling, boot) || App.Changes.NeedsRestart(SettingId.MemoryIntegrity, boot)));
            _refreshing = true;
            foreach (var (id, (toggle, undo)) in _rows)
            {
                toggle.IsOn = state[id].On;
                undo.Visibility = Format.Show(state[id].CanUndo);
            }
            RestartBar.IsOpen = restart;
            BatteryBar.IsOpen = !SystemInfo.OnAcPower();
        }
        catch (Exception ex) { Report(InfoBarSeverity.Error, "Your settings couldn't be read", ex.Message); }
        finally { _refreshing = false; }
    }

    void ShowAppList()
    {
        AppsExpander.Items.Clear();
        foreach (var name in App.Store.State.AppsToClose)
        {
            var remove = new Button { Content = "Remove" };
            AutomationProperties.SetName(remove, $"Remove {name}");
            remove.Click += (_, _) => EditList(list => list.Remove(name));
            AppsExpander.Items.Add(new SettingsCard { Header = name, Content = remove });
        }

        var box = new TextBox { PlaceholderText = "Process name, for example Discord", Width = 280 };
        AutomationProperties.SetName(box, "App to add");
        var add = new Button { Content = "Add" };
        add.Click += (_, _) => Add(box.Text);
        box.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; Add(box.Text); } };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(box);
        row.Children.Add(add);
        AppsExpander.Items.Add(new SettingsCard { Header = "Add an app", Content = row });
    }

    void Add(string text)
    {
        if (CloseApps.Normalize(text, out var problem) is not { } name)
        {
            Report(InfoBarSeverity.Error, "That app can't be added", problem!);
            return;
        }
        EditList(list => { if (!list.Contains(name, StringComparer.OrdinalIgnoreCase)) list.Add(name); });
    }

    void EditList(Action<List<string>> edit)
    {
        MessageBar.IsOpen = false;
        edit(App.Store.State.AppsToClose);
        try { App.Store.Save(); }
        catch (Exception ex) { Report(InfoBarSeverity.Error, "The list couldn't be saved", ex.Message); }
        ShowAppList();
    }

    void Report(InfoBarSeverity severity, string title, string message)
    {
        MessageBar.Severity = severity;
        MessageBar.Title = title;
        MessageBar.Message = message;
        MessageBar.IsOpen = true;
        MessageBar.StartBringIntoView();
    }
}
