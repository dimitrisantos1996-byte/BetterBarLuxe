using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BetterBarApp.Services;

/// <summary>A shared frozen image source and a fresh Image for each menu.</summary>
public static class AppImages
{
    public static ImageSource Icon { get; } = Load();

    private static ImageSource Load()
    {
        // The executable ICO can contain PNG-compressed frames. Do not let a
        // WPF/WIC decoder failure poison this type initializer and crash menus.
        foreach (string resource in new[] { "Resources/BblStart.png", "app.ico" })
        {
            try
            {
                var img = new BitmapImage();
                img.BeginInit();
                img.UriSource = new Uri("pack://application:,,,/BetterBarApp;component/" + resource);
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.EndInit();
                img.Freeze();
                return img;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceWarning("BBL icon resource {0}: {1}", resource, ex.Message);
            }
        }

        // Last-resort vector icon: branding must never prevent opening a menu.
        var geometry = Geometry.Parse("M0,0 H16 V16 H0 Z M2,2 H14 V5 H2 Z M2,7 H14 V10 H2 Z M2,12 H14 V14 H2 Z");
        var drawing = new GeometryDrawing(Brushes.MediumPurple, null, geometry);
        var fallback = new DrawingImage(drawing);
        fallback.Freeze();
        return fallback;
    }

    public static Image NewIcon(double size = 16) => new() { Source = Icon, Width = size, Height = size };
}
