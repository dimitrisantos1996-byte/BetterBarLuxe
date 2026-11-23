using System.Windows;
using System.Windows.Media;

namespace BetterBarApp.Services;

/// <summary>
/// Background tint and real Gaussian blur strength. BBL now captures the
/// unobstructed desktop surface and draws it through WPF's BlurEffect, instead
/// of relying on a native DWM accent that rendered solid/black on Windows 11.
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

    /// <summary>Blur strength 0–100 maps to an actual WPF Gaussian
    /// radius (0–30 DIP), not to transparency over a native black window.</summary>
    public static double BlurRadius(int strength) =>
        Math.Clamp(strength, 0, 100) * 0.30;

    /// <summary>Allow the captured backdrop to show even when the user's
    /// normal panel background opacity is 100. Taskbar opacity still controls
    /// how pronounced the chosen theme colour is on top of the blurred view.</summary>
    public static Color BlurTint(Color effectiveColour)
    {
        int alpha = (int)Math.Round(effectiveColour.A * 0.45);
        return Color.FromArgb((byte)Math.Clamp(alpha, 0, 255),
            effectiveColour.R, effectiveColour.G, effectiveColour.B);
    }

    // The background is rendered *inside the existing layered WPF bar*, so
    // unlike DWM Acrylic it works in auto-hide mode too. Horizontal/vertical
    // and normal/auto-hidden panels all use exactly the same capture pipeline.
    public static bool ShouldUseBlur(bool enabled, bool autoHide) => enabled;

    public static bool WantsBlur(bool autoHide) =>
        ShouldUseBlur(AppPrefs.TaskbarBlur, autoHide);

    public static bool NeedsLayered(bool autoHide) =>
        autoHide || WantsBlur(autoHide) || EffectiveColour().A < 255;
}
