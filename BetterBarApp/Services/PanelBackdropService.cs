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

    // Legacy preferences had no master switch. Keep an active effect enabled
    // after upgrading; solid backgrounds start with the new switch off.
    public static bool LegacyBackdropEnabled(bool blur, int opacity) =>
        blur || opacity < 100;

    public static int EffectiveOpacity(bool enabled, bool blur, int savedOpacity) =>
        !enabled || blur ? 100 : Math.Clamp(savedOpacity, 0, 100);

    public static Color EffectiveColour()
    {
        var colour = ThemeColour();
        if (!AppPrefs.TaskbarBackdropEnabled)
            return Color.FromArgb(255, colour.R, colour.G, colour.B);
        return WithOpacity(colour, AppPrefs.EffectiveTaskbarOpacity);
    }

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

    /// <summary>Blend the user's taskbar background colour over the blurred screenshot.
    /// The tint slider controls the overlay opacity independently from the
    /// Gaussian blur-radius slider; taskbar opacity remains its master alpha.
    /// In particular, a 100% tint does not alter the blur kernel radius.</summary>
    public static Color BlurTint(Color background, int tintPercent, int panelOpacity)
    {
        double fraction = Math.Clamp(tintPercent, 0, 100) / 100.0
                        * Math.Clamp(panelOpacity, 0, 100) / 100.0;
        int alpha = (int)Math.Round(background.A * fraction, MidpointRounding.AwayFromZero);
        return Color.FromArgb((byte)Math.Clamp(alpha, 0, 255),
            background.R, background.G, background.B);
    }

    public static Color AccentColour()
    {
        var brush = Application.Current?.TryFindResource("Accent") as SolidColorBrush;
        return brush?.Color ?? ThemeColour();
    }

    // The background is rendered *inside the existing layered WPF bar*, so
    // unlike DWM Acrylic it works in auto-hide mode too. Horizontal/vertical
    // and normal/auto-hidden panels all use exactly the same capture pipeline.
    public static bool ShouldUseBlur(bool enabled, bool autoHide) => enabled;

    public static bool WantsBlur(bool autoHide) =>
        ShouldUseBlur(AppPrefs.TaskbarBackdropEnabled && AppPrefs.TaskbarBlur, autoHide);

    public static bool NeedsLayered(bool autoHide) =>
        autoHide || WantsBlur(autoHide) || EffectiveColour().A < 255;
}
