using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;

namespace BetterBarApp.Services;

/// <summary>
/// Configures the backdrop for the real AppBar HWND. Ordinary transparency uses
/// WPF's per-pixel layered window; blur uses non-layered Windows 11 DWM Acrylic.
/// Those two rendering modes are incompatible, hence PanelManager recreates only
/// bars whose backdrop mode actually changes.
/// </summary>
public static class PanelBackdropService
{
    public static Color ThemeColour()
    {
        var brush = Application.Current?.TryFindResource("PanelBackground") as SolidColorBrush;
        return brush?.Color ?? Color.FromRgb(28, 28, 28);
    }

    /// <summary>Theme alpha and user opacity are multiplied, not substituted.</summary>
    public static Color EffectiveColour()
    {
        return WithOpacity(ThemeColour(), AppPrefs.TaskbarOpacity);
    }

    /// <summary>Pure, DPI-independent opacity calculation for regression tests.</summary>
    public static Color WithOpacity(Color colour, int percentage)
    {
        int alpha = (int)Math.Round(colour.A *
            Math.Clamp(percentage, 0, 100) / 100.0);
        return Color.FromArgb((byte)Math.Clamp(alpha, 0, 255),
            colour.R, colour.G, colour.B);
    }

    public static bool WantsBlur(bool autoHide) =>
        !autoHide && AppPrefs.TaskbarBlur && EffectiveColour().A > 0;

    public static bool NeedsLayered(bool autoHide) =>
        autoHide || (!WantsBlur(autoHide) && EffectiveColour().A < 255);

    /// <summary>Windows 11 documented transient backdrop, with an older Acrylic
    /// fallback. Must run after the HWND exists, on its WPF dispatcher.</summary>
    public static bool EnableBlur(IntPtr hwnd, Color tint)
    {
        if (hwnd == IntPtr.Zero) return false;
        try
        {
            // Value 3 = DWMSBT_TRANSIENTWINDOW (Desktop Acrylic, Win11 22H2+).
            int kind = 3;
            int hr = DwmSetWindowAttribute(hwnd, 38, ref kind, sizeof(int));
            var glass = new MARGINS(-1);
            int glassResult = DwmExtendFrameIntoClientArea(hwnd, ref glass);
            if (hr == 0 && glassResult == 0) return true;
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
        catch (SEHException) { }

        try
        {
            // Compatibility path for older Windows 10/11: ACCENT_ENABLE_ACRYLICBLURBEHIND.
            // Only use when the supported Windows 11 DWM backdrop was unavailable.
            uint opacity = (uint)Math.Clamp((int)tint.A, 1, 225);
            uint abgr = (opacity << 24) | ((uint)tint.B << 16) |
                        ((uint)tint.G << 8) | tint.R;
            return SetAccent(hwnd, 4, unchecked((int)abgr));
        }
        catch (DllNotFoundException) { return false; }
        catch (EntryPointNotFoundException) { return false; }
        catch (SEHException) { return false; }
    }

    public static void DisableBlur(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        try
        {
            int kind = 1; // DWMSBT_NONE
            DwmSetWindowAttribute(hwnd, 38, ref kind, sizeof(int));
            var margins = new MARGINS(0);
            DwmExtendFrameIntoClientArea(hwnd, ref margins);
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
        catch (SEHException) { }
        try { SetAccent(hwnd, 0, 0); }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
        catch (SEHException) { }
    }

    private static bool SetAccent(IntPtr hwnd, int state, int colour)
    {
        var policy = new ACCENT_POLICY { AccentState = state, GradientColor = colour };
        IntPtr mem = Marshal.AllocHGlobal(Marshal.SizeOf<ACCENT_POLICY>());
        try
        {
            Marshal.StructureToPtr(policy, mem, false);
            var data = new WINDOWCOMPOSITIONATTRIBDATA
            {
                Attribute = 19, // WCA_ACCENT_POLICY
                Data = mem,
                SizeOfData = Marshal.SizeOf<ACCENT_POLICY>(),
            };
            return SetWindowCompositionAttribute(hwnd, ref data) != 0;
        }
        finally { Marshal.FreeHGlobal(mem); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MARGINS
    {
        public int Left, Right, Top, Bottom;
        public MARGINS(int width) => (Left, Right, Top, Bottom) = (width, width, width, width);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ACCENT_POLICY
    {
        public int AccentState;
        public int AccentFlags;
        public int GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWCOMPOSITIONATTRIBDATA
    {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd, int attribute, ref int value, int size);
    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(
        IntPtr hwnd, ref MARGINS margins);
    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(
        IntPtr hwnd, ref WINDOWCOMPOSITIONATTRIBDATA data);
}
