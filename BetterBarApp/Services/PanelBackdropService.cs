using System.Windows;
using System.Windows.Media;

namespace BetterBarApp.Services;

/// <summary>
/// Taskbar alpha and the theme's colour remain normal WPF properties. Actual
/// background blur is rendered by a separate native PanelBlurUnderlay, avoiding
/// the opaque-black client area caused by mixing a DWM glass frame into WPF.
/// </summary>
public static class PanelBackdropService
{
    public static Color ThemeColour()
    {
        var brush = Application.Current?.TryFindResource("PanelBackground") as SolidColorBrush;
        return brush?.Color ?? Color.FromRgb(28, 28, 28);
    }

    public static Color EffectiveColour() =>
        WithOpacity(ThemeColour(), AppPrefs.TaskbarOpacity);

    public static Color WithOpacity(Color colour, int percentage)
    {
        int alpha = (int)Math.Round(colour.A *
            Math.Clamp(percentage, 0, 100) / 100.0);
        return Color.FromArgb((byte)Math.Clamp(alpha, 0, 255),
            colour.R, colour.G, colour.B);
    }

    // The real blur has a fixed Windows-controlled radius. The user slider
    // controls how strongly the tint covers or reveals that background blur.
    public static Color BlurOverlay(Color background, int visibility)
    {
        double strength = Math.Clamp(visibility, 0, 100) / 100.0;
        double fraction = 0.85 - 0.77 * strength; // 85% tint down to 8%
        byte opacity = (byte)Math.Clamp(
            (int)Math.Round(background.A * fraction), 0, 255);
        return Color.FromArgb(opacity, background.R, background.G, background.B);
    }

    public static bool WantsBlur(bool autoHide) =>
        !autoHide && AppPrefs.TaskbarBlur;

    // The WPF layer is always transparent when a separate native blur HWND is
    // underneath it. Otherwise use a layered surface only if alpha is needed.
    public static bool NeedsLayered(bool autoHide) =>
        autoHide || WantsBlur(autoHide) || EffectiveColour().A < 255;
}
