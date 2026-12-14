using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Cascade.App.Views;

public sealed partial class HomePage : Page
{
    public HomePage()
    {
        InitializeComponent();
        PageLayout.Constrain(Scroller, Root, 920);
    }

    private async void OnPickFile(object sender, RoutedEventArgs e)
    {
        var path = await MainWindow.PickOpenFileAsync();
        if (!string.IsNullOrEmpty(path)) App.Window?.OpenArchive(path);
    }

    private void OnCreate(object sender, RoutedEventArgs e) => App.Window?.NavigateTo(typeof(CreatePage));
    private void OnSettings(object sender, RoutedEventArgs e) => App.Window?.NavigateTo(typeof(SettingsPage));
    private void OnAbout(object sender, RoutedEventArgs e) => App.Window?.NavigateTo(typeof(AboutPage));
}
