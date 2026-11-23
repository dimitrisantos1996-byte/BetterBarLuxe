using System.Linq;
using System.Windows;
using System.Windows.Controls;
using BetterBarApp.Services;
using BetterBarApp.Windows;

namespace BetterBarApp.Pages;

public partial class AppearancePage : Page
{
    private bool _loaded;

    public AppearancePage()
    {
        InitializeComponent();
        PageScrolling.Attach(PageScroll, GetType().Name);
        ThemeSelector.ItemsSource  = ThemeService.Available.Select(t => t.Name).ToList();
        ThemeSelector.SelectedItem = ThemeService.Current.Name;
        TaskbarOpacityBox.Value = AppPrefs.TaskbarOpacity;
        TaskbarBlurBox.IsChecked = AppPrefs.TaskbarBlur;
        _loaded = true;
    }

    private void ThemeSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loaded) return;
        if (ThemeSelector.SelectedItem is string name && name != ThemeService.Current.Name)
            ThemeService.Apply(name);
    }

    private void Backdrop_Changed(object sender, RoutedEventArgs e)
    {
        if (!_loaded) return;
        int opacity = TaskbarOpacityBox.Value;
        bool blur = TaskbarBlurBox.IsChecked == true;
        if (AppPrefs.TaskbarOpacity == opacity && AppPrefs.TaskbarBlur == blur)
            return;
        AppPrefs.TaskbarOpacity = opacity;
        AppPrefs.TaskbarBlur = blur;
        AppPrefs.Save();
        PanelManager.RefreshBackdrops();
    }

    private void OpenEditor_Click(object sender, RoutedEventArgs e) =>
        SettingsWindow.Navigate(typeof(ThemeEditorPage));
}
