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
        BlurVisibilitySlider.Value = AppPrefs.TaskbarBlurVisibility;
        BlurVisibilityLabel.Text = $"{AppPrefs.TaskbarBlurVisibility}% ({PanelBackdropService.BlurRadius(AppPrefs.TaskbarBlurVisibility):0.#}px)";
        BlurTintSlider.Value = AppPrefs.TaskbarBlurTint;
        BlurTintLabel.Text = $"{AppPrefs.TaskbarBlurTint}%";
        SmoothAutoHideBlurBox.IsChecked = AppPrefs.TaskbarSmoothAutoHideBlur;
        BlurStatusText.Text = PanelBackdropCapture.Status;
        Loaded += (_, _) => PanelBackdropCapture.StatusChanged += OnBlurStatusChanged;
        Unloaded += (_, _) => PanelBackdropCapture.StatusChanged -= OnBlurStatusChanged;
        IconTintEnabledBox.IsChecked = AppPrefs.IconTintEnabled;
        IconTintColourPicker.Value = AppPrefs.IconTintColour;
        IconTintModeBox.SelectedIndex = (int)AppPrefs.IconTintMode;
        IconTintStrengthSlider.Value = AppPrefs.IconTintStrength;
        IconTintStrengthLabel.Text = $"{AppPrefs.IconTintStrength}%";
        _loaded = true;
    }

    private void ThemeSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loaded) return;
        if (ThemeSelector.SelectedItem is string name && name != ThemeService.Current.Name)
            ThemeService.Apply(name);
    }

    private void OnBlurStatusChanged() =>
        BlurStatusText.Text = PanelBackdropCapture.Status;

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

    private void BlurVisibility_Changed(object sender,
                                        RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_loaded) return;
        int visibility = (int)Math.Round(BlurVisibilitySlider.Value);
        BlurVisibilityLabel.Text = $"{visibility}% ({PanelBackdropService.BlurRadius(visibility):0.#}px)";
        if (visibility == AppPrefs.TaskbarBlurVisibility) return;
        AppPrefs.TaskbarBlurVisibility = visibility;
        AppPrefs.Save();
        PanelManager.RefreshBackdrops();
    }

    private void BlurTint_Changed(object sender,
                                   RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_loaded) return;
        int value = (int)Math.Round(BlurTintSlider.Value);
        BlurTintLabel.Text = $"{value}%";
        if (value == AppPrefs.TaskbarBlurTint) return;
        AppPrefs.TaskbarBlurTint = value;
        AppPrefs.Save();
        PanelManager.RefreshBackdrops();
    }

    private void SmoothAutoHideBlur_Changed(object sender, RoutedEventArgs e)
    {
        if (!_loaded) return;
        bool enabled = SmoothAutoHideBlurBox.IsChecked == true;
        if (enabled == AppPrefs.TaskbarSmoothAutoHideBlur) return;
        AppPrefs.TaskbarSmoothAutoHideBlur = enabled;
        AppPrefs.Save();
        PanelManager.RefreshBackdrops();
    }

    private void IconTint_Changed(object sender, RoutedEventArgs e)
    {
        if (!_loaded) return;
        bool enabled = IconTintEnabledBox.IsChecked == true;
        string colour = IconTintColourPicker.Value;
        int strength = (int)Math.Round(IconTintStrengthSlider.Value);
        var mode = IconTintModeBox.SelectedIndex switch
        {
            1 => IconTintMode.Monochrome,
            2 => IconTintMode.SmartTint,
            _ => IconTintMode.Tint,
        };
        IconTintStrengthLabel.Text = $"{strength}%";
        if (AppPrefs.IconTintEnabled == enabled &&
            AppPrefs.IconTintColour == colour &&
            AppPrefs.IconTintStrength == strength &&
            AppPrefs.IconTintMode == mode) return;

        AppPrefs.IconTintEnabled = enabled;
        AppPrefs.IconTintColour = colour;
        AppPrefs.IconTintStrength = strength;
        AppPrefs.IconTintMode = mode;
        AppPrefs.Save();
        IconTintService.NotifySettingsChanged();
    }

    private void OpenEditor_Click(object sender, RoutedEventArgs e) =>
        SettingsWindow.Navigate(typeof(ThemeEditorPage));
}
