using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace BetterBarApp.Services;

/// <summary>
/// Optional non-destructive tinting of images on BBL's taskbars. Originals remain
/// attached to their Image element, so live recolouring never recolours an
/// already-tinted image or destroys transparent edges and icon detail.
///
/// Tint and monochrome are computed once per image/settings combination and
/// cached by weak source identity; changes replace the cache rather than
/// repeatedly processing unchanged app/tray icons on every shell snapshot.
/// </summary>
public static class IconTintService
{
    public static event Action? SettingsChanged;
    private sealed class CacheEntry
    {
        public ImageSource? Tinted;
    }

    private static ConditionalWeakTable<ImageSource, CacheEntry> _cache = new();

    private static readonly DependencyProperty OriginalSourceProperty =
        DependencyProperty.RegisterAttached("OriginalSource", typeof(ImageSource),
            typeof(IconTintService), new PropertyMetadata(null));

    private static bool _initialized;
    private static bool _refreshQueued;

    public static void Initialize()
    {
        if (_initialized) return;
        _initialized = true;
        ThemeService.PaletteChanged += UpdateGlyphBrush;
        UpdateGlyphBrush();
    }

    public static void NotifySettingsChanged()
    {
        Initialize();
        _cache = new ConditionalWeakTable<ImageSource, CacheEntry>();
        UpdateGlyphBrush();

        // A colour picker can fire dozens of ValueChanged events while dragged.
        // Combine expensive bitmap redraws into one dispatcher pass, rather than
        // processing hundreds of icons once for EACH intermediate colour.
        if (_refreshQueued) return;
        if (Application.Current == null)
        {
            SettingsChanged?.Invoke();
            return;
        }
        _refreshQueued = true;
        Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.Background,
            new Action(() =>
            {
                _refreshQueued = false;
                SettingsChanged?.Invoke();
            }));
    }

    private static readonly DependencyProperty BypassProperty =
        DependencyProperty.RegisterAttached("Bypass", typeof(bool), typeof(IconTintService),
            new PropertyMetadata(false));

    public static string GlyphResource(bool bypass) => bypass ? "TaskBtnFg" : "BBLIconForeground";

    public static void SetOriginal(Image image, ImageSource? original, bool bypass = false)
    {
        image.SetValue(OriginalSourceProperty, original);
        image.SetValue(BypassProperty, bypass);
        image.Source = Tint(original, bypass);
    }

    public static void Refresh(Image image)
    {
        var original = image.GetValue(OriginalSourceProperty) as ImageSource;
        image.Source = Tint(original, (bool)image.GetValue(BypassProperty));
    }

    public static ImageSource? Tint(ImageSource? original, bool bypass = false)
    {
        if (bypass || original == null || !AppPrefs.IconTintEnabled ||
            AppPrefs.IconTintStrength <= 0) return original;
        Initialize();

        var entry = _cache.GetValue(original, _ => new CacheEntry());
        if (entry.Tinted != null) return entry.Tinted;
        try
        {
            BitmapSource bitmap;
            if (original is BitmapSource source)
                bitmap = source;
            else
            {
                // DrawingImage/SVG-backed WPF images are rasterized at a bounded
                // icon size before tinting. Never rasterize a large UI element.
                int width = double.IsFinite(original.Width) && original.Width > 0
                    ? (int)Math.Clamp(Math.Ceiling(original.Width), 1, 128) : 64;
                int height = double.IsFinite(original.Height) && original.Height > 0
                    ? (int)Math.Clamp(Math.Ceiling(original.Height), 1, 128) : 64;
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen())
                    dc.DrawImage(original, new Rect(0, 0, width, height));
                var rendered = new RenderTargetBitmap(
                    width, height, 96, 96, PixelFormats.Pbgra32);
                rendered.Render(visual);
                rendered.Freeze();
                bitmap = rendered;
            }

            // Icons from application manifests can expose 256–1024px sources
            // even when drawn at 16px on the bar. Cap recolouring at 128px to
            // prevent excessive UI allocations/latency on rapid tint changes.
            if (bitmap.PixelWidth > 128 || bitmap.PixelHeight > 128)
            {
                double factor = Math.Min(128.0 / bitmap.PixelWidth,
                                         128.0 / bitmap.PixelHeight);
                var scaled = new TransformedBitmap(bitmap,
                    new ScaleTransform(factor, factor));
                scaled.Freeze();
                bitmap = scaled;
            }

            var normalized = bitmap.Format == PixelFormats.Bgra32
                ? bitmap : new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
            int stride = checked(normalized.PixelWidth * 4);
            byte[] pixels = new byte[checked(stride * normalized.PixelHeight)];
            normalized.CopyPixels(pixels, stride, 0);

            var tint = SelectedColour;
            TintPixelsBgra32(pixels, tint, AppPrefs.IconTintMode,
                AppPrefs.IconTintStrength);
            var result = BitmapSource.Create(normalized.PixelWidth,
                normalized.PixelHeight, normalized.DpiX, normalized.DpiY,
                PixelFormats.Bgra32, null, pixels, stride);
            result.Freeze();
            entry.Tinted = result;
            return result;
        }
        catch
        {
            // A misbehaving icon provider must never make the taskbar disappear.
            return original;
        }
    }

    public static Color SelectedColour
    {
        get
        {
            try
            {
                var colour = (Color)ColorConverter.ConvertFromString(
                    AppPrefs.IconTintColour)!;
                return Color.FromRgb(colour.R, colour.G, colour.B);
            }
            catch { return Color.FromRgb(0xA7, 0x8B, 0xFA); }
        }
    }

    /// <summary>
    /// BGRA32 straight-alpha pixels. Tint blends the target colour with the
    /// original's luminance to retain shading, while Monochrome replaces RGB
    /// with one solid colour. Both preserve per-pixel transparency exactly.
    /// </summary>
    public static void TintPixelsBgra32(byte[] pixels, Color target,
                                         IconTintMode mode, int strengthPercent)
    {
        int strength = Math.Clamp(strengthPercent, 0, 100);
        if (strength == 0) return;

        for (int i = 0; i + 3 < pixels.Length; i += 4)
        {
            if (pixels[i + 3] == 0) continue;
            int blue = pixels[i], green = pixels[i + 1], red = pixels[i + 2];
            double shading = mode == IconTintMode.Monochrome ? 1.0 :
                0.25 + 0.75 * (0.2126 * red + 0.7152 * green + 0.0722 * blue) / 255.0;

            // Keep bright, low-saturation whites/neutral highlights intact.
            // Smooth thresholds avoid sharp pixel bands on anti-aliased logos.
            // Saturated pastels (e.g. light blue) are still tinted normally.
            double effective = mode == IconTintMode.SmartTint
                ? strength * (1.0 - WhiteRetention(red, green, blue))
                : strength;
            pixels[i] = Blend(blue, target.B * shading, effective);
            pixels[i + 1] = Blend(green, target.G * shading, effective);
            pixels[i + 2] = Blend(red, target.R * shading, effective);
        }
    }

    /// <summary>1 for white/near-white neutral pixels, 0 for coloured or dark
    /// pixels. A soft shoulder preserves light greys without harsh outlines.</summary>
    public static double WhiteRetention(int red, int green, int blue)
    {
        int minimum = Math.Min(red, Math.Min(green, blue));
        int maximum = Math.Max(red, Math.Max(green, blue));
        double lightness = Math.Clamp((minimum - 195) / 45.0, 0.0, 1.0);
        double neutrality = Math.Clamp((45 - (maximum - minimum)) / 35.0, 0.0, 1.0);
        return lightness * neutrality;
    }

    private static byte Blend(double original, double target, double strength)
        => (byte)Math.Clamp((int)Math.Round(
            original + (target - original) * strength / 100.0), 0, 255);

    /// <summary>Dynamic foreground for vector icons such as Start, speaker,
    /// power and launcher Add; regular text labels retain their theme colours.</summary>
    private static void UpdateGlyphBrush()
    {
        if (Application.Current == null) return;
        Color baseColour = (Application.Current.TryFindResource("TaskBtnFg")
                            as SolidColorBrush)?.Color ?? Colors.White;
        Color output = baseColour;
        if (AppPrefs.IconTintEnabled)
        {
            Color tint = SelectedColour;
            int strength = Math.Clamp(AppPrefs.IconTintStrength, 0, 100);
            double effective = AppPrefs.IconTintMode == IconTintMode.SmartTint
                ? strength * (1.0 - WhiteRetention(baseColour.R, baseColour.G, baseColour.B))
                : strength;
            output = Color.FromArgb(baseColour.A,
                Blend(baseColour.R, tint.R, effective),
                Blend(baseColour.G, tint.G, effective),
                Blend(baseColour.B, tint.B, effective));
        }
        var brush = new SolidColorBrush(output);
        brush.Freeze();
        Application.Current.Resources["BBLIconForeground"] = brush;
    }
}

/// <summary>How coloured icon pixels should be recoloured.</summary>
public enum IconTintMode
{
    Tint = 0,
    Monochrome = 1,
    SmartTint = 2,
}
