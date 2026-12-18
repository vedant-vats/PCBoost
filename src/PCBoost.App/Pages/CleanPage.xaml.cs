using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PCBoost.Core;

namespace PCBoost.App.Pages;

public sealed partial class CleanRow(CleanItem item, long? bytes) : INotifyPropertyChanged
{
    static readonly PropertyChangedEventArgs All = new(null);
    string _detail = bytes is { } b ? Format.Bytes(b) : item.Action == CleanAction.Trim ? "" : "Size not known";
    bool? _selected = item.Group == CleanGroup.Files && bytes != 0;
    bool _busy;

    public event PropertyChangedEventHandler? PropertyChanged;
    public CleanItem Item => item;
    public long? Bytes => bytes;
    public string Detail { get => _detail; set { _detail = value; PropertyChanged?.Invoke(this, All); } }
    public bool? Selected { get => _selected; set { _selected = value; PropertyChanged?.Invoke(this, All); } }
    public bool Busy { set { _busy = value; PropertyChanged?.Invoke(this, All); } }
    public bool Enabled => !_busy && bytes != 0;

    public string Glyph => item.Action switch
    {
        CleanAction.WindowsUpdate => "\uE895",
        CleanAction.DeliveryOptimization => "\uE896",
        CleanAction.RecycleBin => "\uE74D",
        CleanAction.ComponentCleanup => "\uE90F",
        CleanAction.Trim => "\uEDA2",
        _ => item.Group == CleanGroup.AskFirst ? "\uE7FC" : "\uE8B7",
    };
}

public sealed partial class CleanPage : Page
{
    List<CleanRow> _rows = [];
    bool _cleaned;

    public CleanPage() => InitializeComponent();

    async void Scan(object sender, RoutedEventArgs e)
    {
        ResultBar.IsOpen = false;
        Show(ScanningPanel);
        try
        {
            _rows = await Task.Run(() => App.CleanItems().AsParallel().AsOrdered().WithDegreeOfParallelism(4)
                .Select(i => new CleanRow(i, Cleaning.Measure(i))).ToList());
        }
        catch (Exception ex)
        {
            Report(InfoBarSeverity.Error, "The scan didn't finish", (ex as AggregateException)?.InnerException?.Message ?? ex.Message);
            Show(StartPanel);
            return;
        }
        foreach (var r in _rows) r.PropertyChanged += (_, _) => UpdateTotal();
        SafeList.ItemsSource = _rows.Where(r => r.Item.Group == CleanGroup.Files).ToList();
        AskList.ItemsSource = _rows.Where(r => r.Item.Group == CleanGroup.AskFirst).ToList();
        _cleaned = false;
        Show(ListPanel);
        CleanButton.Visibility = Visibility.Visible;
        UpdateTotal();
        if (_rows.All(r => r.Bytes is null or 0)) Report(InfoBarSeverity.Informational, "Nothing to remove", "There are no leftover files to clean right now.");
    }

    async void Clean(object sender, RoutedEventArgs e)
    {
        var chosen = _rows.Where(r => r.Selected == true).ToList();
        var warnings = chosen.Where(r => r.Item.Warning is not null).ToList();
        if (warnings.Count > 0)
        {
            var list = new StackPanel { Spacing = 12 };
            foreach (var w in warnings)
            {
                var block = new StackPanel();
                block.Children.Add(new TextBlock { Text = w.Item.Title, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });
                block.Children.Add(new TextBlock { Text = w.Item.Warning, Style = (Style)Application.Current.Resources["BodyTextBlockStyle"] });
                list.Children.Add(block);
            }
            if (!await App.Confirm(XamlRoot, "Before you clean", list, "Clean selected")) return;
        }
        if (App.Busy) return;

        App.Busy = true;
        ResultBar.IsOpen = false;
        SetBusy(true);
        long freed = 0;
        var failed = 0;
        try
        {
            var before = Cleaning.FreeBytes();
            for (var i = 0; i < chosen.Count; i++)
            {
                var row = chosen[i];
                Total.Text = $"Cleaning {i + 1} of {chosen.Count}: {row.Item.Title}";
                row.Detail = "Cleaning";
                var outcome = await Task.Run(() => App.RunClean(row.Item));
                freed += outcome.FreedBytes;
                if (outcome.Failed) failed++;
                row.Detail = outcome.FreedBytes > 0 ? $"{outcome.Message}, freed {Format.Bytes(outcome.FreedBytes)}" : outcome.Message;
            }
            var after = Cleaning.FreeBytes();

            var space = $"Free space on {Cleaning.Drive.Name.TrimEnd('\\')} went from {Format.Bytes(before)} to {Format.Bytes(after)}.";
            if (failed > 0) space += failed == 1 ? " One item had a problem. See the list below." : $" {failed} items had a problem. See the list below.";
            Report(failed > 0 ? InfoBarSeverity.Warning : InfoBarSeverity.Success, $"Freed {Format.Bytes(freed)}", space);
            App.Changes.Record(ChangeKind.Clean, $"Cleaned {chosen.Count} {(chosen.Count == 1 ? "item" : "items")}, freed {Format.Bytes(freed)}");
        }
        catch (Exception ex) { Report(InfoBarSeverity.Error, "Cleaning didn't finish", ex.Message); }
        finally
        {
            App.Busy = false;
            _cleaned = true;
            CleanRing.IsActive = false;
            CleanRing.Visibility = Visibility.Collapsed;
            // Sizes are out of date now, so cleaning again needs a new scan.
            CleanButton.Visibility = Visibility.Collapsed;
            RescanButton.IsEnabled = true;
            Total.Text = $"Freed {Format.Bytes(freed)}";
        }
    }

    void SetBusy(bool busy)
    {
        foreach (var r in _rows) r.Busy = busy;
        CleanRing.IsActive = busy;
        CleanRing.Visibility = Format.Show(busy);
        CleanButton.IsEnabled = RescanButton.IsEnabled = !busy;
    }

    void UpdateTotal()
    {
        if (App.Busy || _cleaned) return;
        var chosen = _rows.Where(r => r.Selected == true).ToList();
        Total.Text = chosen.Count == 0 ? "Nothing selected"
            : $"{Format.Bytes(chosen.Sum(r => r.Bytes ?? 0))} selected" + (chosen.Any(r => r.Item.Action == CleanAction.ComponentCleanup) ? ", plus component cleanup" : "");
        CleanButton.IsEnabled = chosen.Count > 0;
    }

    void Show(UIElement panel)
    {
        StartPanel.Visibility = Format.Show(panel == StartPanel);
        ScanningPanel.Visibility = Format.Show(panel == ScanningPanel);
        ListPanel.Visibility = Footer.Visibility = Format.Show(panel == ListPanel);
    }

    void Report(InfoBarSeverity severity, string title, string message)
    {
        ResultBar.Severity = severity;
        ResultBar.Title = title;
        ResultBar.Message = message;
        ResultBar.IsOpen = true;
    }
}
