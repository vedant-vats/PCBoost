using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace PCBoost.App.Pages;

public sealed partial class WelcomePage : Page
{
    public WelcomePage() => InitializeComponent();
    void Start(object sender, RoutedEventArgs e) => App.Window.FinishWelcome();
}
