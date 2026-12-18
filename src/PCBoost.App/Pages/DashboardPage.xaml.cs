using System.Diagnostics;
using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PCBoost.Core;

namespace PCBoost.App.Pages;

public sealed partial class DashboardPage : Page
{
    CancellationTokenSource? _live;

    public DashboardPage() => InitializeComponent();

    async void OnLoaded(object sender, RoutedEventArgs e)
    {
        var live = _live = new();
        var problems = new List<string>();

        // Each part loads on its own, so one failure doesn't blank the page.
        var boot = SystemInfo.BootTime;
        var usage = Load(ReadUsage);
        var settings = Load(() => new
        {
            Plan = App.Settings.ActivePlanName(),
            Power = App.Settings.IsOn(SettingId.PowerPlan),
            GameMode = App.Settings.IsOn(SettingId.GameMode),
            Scheduling = App.Settings.IsOn(SettingId.GpuScheduling),
            Integrity = App.Settings.IsOn(SettingId.MemoryIntegrity),
            IntegrityRestart = App.Changes.NeedsRestart(SettingId.MemoryIntegrity, boot),
            SchedulingRestart = App.Changes.NeedsRestart(SettingId.GpuScheduling, boot),
        });
        var running = Load(() => new { Value = App.IntegrityRunning() });
        var cpu = Load(SystemInfo.Cpu);
        var gpus = Load(SystemInfo.Gpus);
        var startup = Load(SystemInfo.StartupApps);
        var apps = Load(() => SystemInfo.TopApps(8));
        var anotherUser = Load(() => new { Value = SystemInfo.RunsAsAnotherUser() });
        await Task.WhenAll(usage, settings, running, cpu, gpus, startup, apps, anotherUser);
        if (live.IsCancellationRequested) return;

        CpuCard.Description = cpu.Result ?? "Unknown";
        GpuCard.Description = gpus.Result ?? "Unknown";
        FillList(AppsExpander, (apps.Result ?? []).Select(a => (a.Name, Format.Bytes(a.Bytes))), "Nothing to show");
        FillList(StartupExpander, (startup.Result ?? []).Select(n => (n, "")), "No apps start with Windows");

        var improve = new List<string>();
        if (settings.Result is { } s)
        {
            PlanText.Text = s.Plan;
            GameModeText.Text = OnOff(s.GameMode);
            SchedulingText.Text = OnOff(s.Scheduling) + (s.SchedulingRestart ? " after restart" : "");
            // The registry holds the choice. Windows reports what is really running, which a policy can change.
            IntegrityText.Text = s.IntegrityRestart ? $"{OnOff(s.Integrity)} after restart"
                : OnOff(running.Result?.Value ?? s.Integrity);
            if (!s.Power) improve.Add("power plan");
            if (!s.GameMode) improve.Add("Game Mode");
            if (!s.Scheduling) improve.Add("GPU scheduling");
            RestartBar.IsOpen = s.IntegrityRestart || s.SchedulingRestart;
        }
        if (usage.Result is { } u)
        {
            ShowUsage(u);
            if (u.DiskFree < u.DiskTotal / 10) improve.Add("free space");
        }

        Status.Text = problems.Count > 0 ? "Some checks didn't finish"
            : improve.Count switch { 0 => "Ready", 1 => "1 thing can be improved", var n => $"{n} things can be improved" };
        StatusDetail.Text = improve.Count == 0
            ? problems.Count > 0 ? "The details below may be incomplete." : "Your settings are set up for games."
            : $"Worth a look: {string.Join(", ", improve)}.";
        ErrorBar.Message = string.Join(" ", problems.Distinct());
        ErrorBar.IsOpen = problems.Count > 0;
        BatteryBar.IsOpen = !SystemInfo.OnAcPower();
        UserBar.IsOpen = anotherUser.Result?.Value == true;
        LoadingPanel.Visibility = Visibility.Collapsed;
        Body.Visibility = Visibility.Visible;

        try
        {
            while (true)
            {
                await Task.Delay(5000, live.Token);
                var next = await Task.Run(ReadUsage);
                if (live.IsCancellationRequested) return;
                ShowUsage(next);
                BatteryBar.IsOpen = !SystemInfo.OnAcPower();
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            ErrorBar.Message = ex.Message;
            ErrorBar.IsOpen = true;
        }

        async Task<T?> Load<T>(Func<T> read) where T : class
        {
            try { return await Task.Run(read); }
            catch (Exception ex) { problems.Add(ex.Message); return null; }
        }
    }

    void OnUnloaded(object sender, RoutedEventArgs e) => _live?.Cancel();

    sealed record Usage(string Drive, long DiskTotal, long DiskFree, long RamTotal, long RamFree, GpuReading? Gpu);

    static Usage ReadUsage()
    {
        var drive = Cleaning.Drive;
        var ram = SystemInfo.Memory();
        return new(drive.Name.TrimEnd('\\'), drive.TotalSize, drive.AvailableFreeSpace, ram.Total, ram.Available, SystemInfo.Gpu());
    }

    void ShowUsage(Usage u)
    {
        DiskCard.Header = $"Free space on {u.Drive}";
        DiskText.Text = $"{Format.Bytes(u.DiskFree)} free of {Format.Bytes(u.DiskTotal)}";
        DiskBar.Value = 100d * (u.DiskTotal - u.DiskFree) / Math.Max(1, u.DiskTotal);
        RamText.Text = $"{Format.Bytes(u.RamTotal - u.RamFree)} used of {Format.Bytes(u.RamTotal)}";
        RamBar.Value = 100d * (u.RamTotal - u.RamFree) / Math.Max(1, u.RamTotal);
        GpuText.Text = u.Gpu is null ? "No live reading" : string.Join(", ", new[]
        {
            u.Gpu.Temperature is { } t ? $"{t:N0} °C" : null,
            u.Gpu.ClockMhz is { } c ? $"{c:N0} MHz" : null,
            u.Gpu.Watts is { } w ? $"{w:N0} W" : null,
        }.Where(p => p is not null));
    }

    static void FillList(SettingsExpander expander, IEnumerable<(string Name, string Value)> rows, string empty)
    {
        expander.Items.Clear();
        foreach (var (name, value) in rows)
            expander.Items.Add(new SettingsCard
            {
                Header = name,
                Content = new TextBlock { Text = value, Style = (Style)Application.Current.Resources["CardValue"] },
            });
        if (expander.Items.Count == 0) expander.Items.Add(new SettingsCard { Header = empty });
    }

    static string OnOff(bool on) => on ? "On" : "Off";
    void OpenBoost(object sender, RoutedEventArgs e) => App.Window.GoTo("Boost");

    void OpenStartupSettings(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:startupapps") { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex)
        {
            ErrorBar.Message = ex.Message;
            ErrorBar.IsOpen = true;
        }
    }
}
