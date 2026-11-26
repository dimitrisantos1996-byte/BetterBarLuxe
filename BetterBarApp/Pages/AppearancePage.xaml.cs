using System.Linq;
using System.Windows;
using System.Windows.Controls;
using BetterBarApp.Services;
using BetterBarApp.Windows;

namespace BetterBarApp.Pages;

public partial class AppearancePage : Page
{
    private bool _loaded;
    private bool _loadingMonitorMoveAppearance;

    public AppearancePage()
    {
        InitializeComponent();
        PageScrolling.Attach(PageScroll, GetType().Name);
        ThemeSelector.ItemsSource  = ThemeService.Available.Select(t => t.Name).ToList();
        ThemeSelector.SelectedItem = ThemeService.Current.Name;
        TaskbarOpacityBox.Value = AppPrefs.TaskbarOpacity;
        UpdateBackdropControls();
        BlurVisibilitySlider.Value = AppPrefs.TaskbarBlurVisibility;
        BlurVisibilityLabel.Text = $"{AppPrefs.TaskbarBlurVisibility}% ({PanelBackdropService.BlurRadius(AppPrefs.TaskbarBlurVisibility):0.#}px)";
        BlurTintSlider.Value = AppPrefs.TaskbarBlurTint;
        BlurTintLabel.Text = $"{AppPrefs.TaskbarBlurTint}%";
        NormalBlurFpsBox.SelectedIndex = AutoHideBlurMotion.NormalizeNormalFps(AppPrefs.TaskbarNormalBlurFps) switch
        {
            3 => 0, 15 => 1, 60 => 3, _ => 2,
        };
        SmoothAutoHideBlurBox.IsChecked = AppPrefs.TaskbarSmoothAutoHideBlur;
        BlurStatusText.Text = PanelBackdropCapture.Status;
        Loaded += (_, _) => PanelBackdropCapture.StatusChanged += OnBlurStatusChanged;
        Unloaded += (_, _) => PanelBackdropCapture.StatusChanged -= OnBlurStatusChanged;
        IconTintEnabledBox.IsChecked = AppPrefs.IconTintEnabled;
        IconTintColourPicker.Value = AppPrefs.IconTintColour;
        IconTintModeBox.SelectedIndex = (int)AppPrefs.IconTintMode;
        IconTintStrengthSlider.Value = AppPrefs.IconTintStrength;
        IconTintStrengthLabel.Text = $"{AppPrefs.IconTintStrength}%";
        LoadMonitorMoveAppearance();
        Loaded += (_, _) => LoadMonitorMoveAppearance();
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

    private void UpdateBackdropControls()
    {
        bool enabled = AppPrefs.TaskbarBackdropEnabled;
        bool blur = enabled && AppPrefs.TaskbarBlur;
        BackdropEnabledBox.IsChecked = enabled;
        EnableBlurBox.IsChecked = blur;
        TaskbarBlurBox.IsChecked = blur;
        TransparencyCard.Visibility = enabled && !blur ? Visibility.Visible : Visibility.Collapsed;
        BlurCard.Visibility = blur ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BackdropEnabled_Changed(object sender, RoutedEventArgs e)
    {
        if (!_loaded) return;
        AppPrefs.TaskbarBackdropEnabled = BackdropEnabledBox.IsChecked == true;
        // Re-enabling always opens transparency. The user's previous opacity
        // and all blur tuning values are retained.
        AppPrefs.TaskbarBlur = false;
        UpdateBackdropControls();
        SaveBackdrop();
    }

    private void BlurMode_Changed(object sender, RoutedEventArgs e)
    {
        if (!_loaded || !AppPrefs.TaskbarBackdropEnabled) return;
        AppPrefs.TaskbarBlur = ReferenceEquals(sender, EnableBlurBox)
            ? EnableBlurBox.IsChecked == true : TaskbarBlurBox.IsChecked == true;
        UpdateBackdropControls();
        SaveBackdrop();
    }

    private void TransparencyOpacity_Changed(object sender, RoutedEventArgs e)
    {
        if (!_loaded || !AppPrefs.TaskbarBackdropEnabled || AppPrefs.TaskbarBlur) return;
        int opacity = TaskbarOpacityBox.Value;
        if (AppPrefs.TaskbarOpacity == opacity) return;
        AppPrefs.TaskbarOpacity = opacity;
        SaveBackdrop();
    }

    private static void SaveBackdrop()
    {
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

    private void NormalBlurFps_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_loaded || NormalBlurFpsBox.SelectedIndex < 0) return;
        int fps = NormalBlurFpsBox.SelectedIndex switch
        {
            0 => 3, 1 => 15, 3 => 60, _ => 30,
        };
        if (fps == AppPrefs.TaskbarNormalBlurFps) return;
        AppPrefs.TaskbarNormalBlurFps = fps;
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

    private void LoadMonitorMoveAppearance()
    {
        _loadingMonitorMoveAppearance = true;
        try
        {
            MonitorMoveAppearanceCard.Visibility = AppPrefs.MonitorMoveButton ? Visibility.Visible : Visibility.Collapsed;
            MonitorMoveIconPicker.Value = AppPrefs.MonitorMoveIconColour;
            MonitorMoveBackgroundPicker.Value = AppPrefs.MonitorMoveBackground;
            UpdateMonitorMovePreview();
        }
        finally { _loadingMonitorMoveAppearance = false; }
    }

    private void UpdateMonitorMovePreview()
    {
        MonitorMovePreviewIcon.Stroke = new System.Windows.Media.SolidColorBrush(
            MonitorMoveService.ParseAppearanceColour(AppPrefs.MonitorMoveIconColour, AppPrefs.DefaultMonitorMoveIconColour));
        MonitorMovePreviewBackground.Background = new System.Windows.Media.SolidColorBrush(
            MonitorMoveService.ParseAppearanceColour(AppPrefs.MonitorMoveBackground, AppPrefs.DefaultMonitorMoveBackground));
    }

    private void MonitorMoveAppearance_Changed(object sender, RoutedEventArgs e)
    {
        if (!_loaded || _loadingMonitorMoveAppearance || !AppPrefs.MonitorMoveButton) return;
        string icon = MonitorMoveIconPicker.Value;
        string background = MonitorMoveBackgroundPicker.Value;
        if (icon == AppPrefs.MonitorMoveIconColour && background == AppPrefs.MonitorMoveBackground) return;
        AppPrefs.MonitorMoveIconColour = icon;
        AppPrefs.MonitorMoveBackground = background;
        AppPrefs.Save();
        UpdateMonitorMovePreview();
        MonitorMoveService.RefreshAppearance();
    }

    private void MonitorMoveAppearance_Reset(object sender, RoutedEventArgs e)
    {
        AppPrefs.MonitorMoveIconColour = AppPrefs.DefaultMonitorMoveIconColour;
        AppPrefs.MonitorMoveBackground = AppPrefs.DefaultMonitorMoveBackground;
        AppPrefs.Save();
        LoadMonitorMoveAppearance();
        MonitorMoveService.RefreshAppearance();
    }

    private void OpenEditor_Click(object sender, RoutedEventArgs e) =>
        SettingsWindow.Navigate(typeof(ThemeEditorPage));
}
