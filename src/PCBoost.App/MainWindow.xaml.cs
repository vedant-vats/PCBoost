using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using PCBoost.App.Pages;
using WinRT.Interop;

namespace PCBoost.App;

public sealed partial class MainWindow : Window
{
    bool _askingToClose;

    public MainWindow(string? problem)
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.TitleBar.PreferredTheme = Application.Current.RequestedTheme == ApplicationTheme.Dark ? TitleBarTheme.Dark : TitleBarTheme.Light;
        Root.ActualThemeChanged += (s, _) =>
            AppWindow.TitleBar.PreferredTheme = s.ActualTheme == ElementTheme.Dark ? TitleBarTheme.Dark : TitleBarTheme.Light;
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "PCBoost.ico"));
        SizeWindow();
        AppWindow.Closing += OnClosing;

        if (problem is not null)
        {
            FatalText.Text = problem;
            FatalPanel.Visibility = Visibility.Visible;
        }
        else if (App.Store.State.WelcomeSeen) ShowMain();
        else
        {
            WelcomeFrame.Visibility = Visibility.Visible;
            WelcomeFrame.Navigate(typeof(WelcomePage));
        }
    }

    public void FinishWelcome()
    {
        App.Store.State.WelcomeSeen = true;
        try { App.Store.Save(); } catch (IOException) { /* the welcome page just shows again next time */ }
        WelcomeFrame.Visibility = Visibility.Collapsed;
        WelcomeFrame.Content = null;
        ShowMain();
        // The tip needs its target on screen first.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, async () =>
        {
            await Task.Delay(500);
            FirstTip.IsOpen = Nav.IsPaneOpen && DashboardItem.IsSelected;
        });
    }

    public void GoTo(string page) =>
        Nav.SelectedItem = Nav.MenuItems.OfType<NavigationViewItem>().First(i => (string)i.Tag == page);

    void ShowMain()
    {
        Nav.Visibility = Visibility.Visible;
        AppTitleBar.IsPaneToggleButtonVisible = true;
        GoTo("Dashboard");
    }

    void Navigate(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        var page = (args.SelectedItem as NavigationViewItem)?.Tag switch
        {
            "Clean" => typeof(CleanPage),
            "Boost" => typeof(BoostPage),
            "History" => typeof(HistoryPage),
            _ => typeof(DashboardPage),
        };
        FirstTip.IsOpen = false;
        PageFrame.Navigate(page, null, new EntranceNavigationTransitionInfo());
        PageFrame.BackStack.Clear();
    }

    void TogglePane(TitleBar sender, object args) => Nav.IsPaneOpen = !Nav.IsPaneOpen;

    async void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (!App.Busy) return;
        args.Cancel = true;
        if (_askingToClose) return;
        _askingToClose = true;
        try
        {
            await new ContentDialog
            {
                XamlRoot = Root.XamlRoot,
                Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"],
                Title = "Cleaning is still running",
                Content = "Wait for it to finish before you close PCBoost.",
                CloseButtonText = "OK",
            }.ShowAsync();
        }
        finally { _askingToClose = false; }
    }

    void SizeWindow()
    {
        var scale = GetDpiForWindow(WindowNative.GetWindowHandle(this)) / 96d;
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        int width = Math.Min((int)(1120 * scale), area.Width), height = Math.Min((int)(800 * scale), area.Height);
        AppWindow.MoveAndResize(new(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height));
        if (AppWindow.Presenter is OverlappedPresenter p)
        {
            p.PreferredMinimumWidth = (int)(500 * scale);
            p.PreferredMinimumHeight = (int)(480 * scale);
        }
    }

    [LibraryImport("user32")]
    private static partial uint GetDpiForWindow(nint window);
}
