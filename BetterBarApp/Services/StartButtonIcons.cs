using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BetterBarApp.Models;
using ShapePath = System.Windows.Shapes.Path;

namespace BetterBarApp.Services;

/// <summary>Shared preview/bar rendering; imports are bounded and kept in settings as PNG.</summary>
public static class StartButtonIcons
{
    private const int MaxSide = 256;
    private const int MaxEncodedLength = 500_000;

    private static BitmapSource? _brand;
    private static BitmapSource? Brand()
    {
        if (_brand != null) return _brand;
        try
        {
            var resource = Application.GetResourceStream(new Uri("pack://application:,,,/Resources/BblStart.png"));
            if (resource == null) return null;
            using var stream = resource.Stream;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return _brand = image;
        }
        catch { return null; }
    }

    public static FrameworkElement Create(StartButtonItem item)
    {
        BitmapSource? bitmap = item.ButtonIcon == StartButtonIconKind.Custom
            ? Decode(item.CustomIconPng) ?? Brand()
            : item.ButtonIcon == StartButtonIconKind.Bbl ? Brand() : null;
        if (bitmap != null)
        {
            var image = new Image { Stretch = Stretch.Uniform, IsHitTestVisible = false };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            IconTintService.SetOriginal(image, bitmap, item.BypassIconTint);
            return image;
        }

        var path = new ShapePath { Stretch = Stretch.Uniform, IsHitTestVisible = false };
        path.SetResourceReference(ShapePath.FillProperty, IconTintService.GlyphResource(item.BypassIconTint));
        string? data = item.ButtonIcon switch
        {
            StartButtonIconKind.Windows => "M0,0 H46 V46 H0 Z M54,0 H100 V46 H54 Z M0,54 H46 V100 H0 Z M54,54 H100 V100 H54 Z",
            StartButtonIconKind.Grid => "M0,0 H28 V28 H0 Z M36,0 H64 V28 H36 Z M72,0 H100 V28 H72 Z M0,36 H28 V64 H0 Z M36,36 H64 V64 H36 Z M72,36 H100 V64 H72 Z M0,72 H28 V100 H0 Z M36,72 H64 V100 H36 Z M72,72 H100 V100 H72 Z",
            StartButtonIconKind.Menu => "M0,6 H100 V24 H0 Z M0,41 H100 V59 H0 Z M0,76 H100 V94 H0 Z",
            StartButtonIconKind.Circle => "F0 M50,0 A50,50 0 1 1 50,100 A50,50 0 1 1 50,0 Z M50,20 A30,30 0 1 1 50,80 A30,30 0 1 1 50,20 Z",
            _ => null,
        };
        if (data == null) path.SetResourceReference(ShapePath.DataProperty, "StartIconGeometry");
        else path.Data = Geometry.Parse(data);
        return path;
    }

    public static string Import(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        if (stream.Length > 16 * 1024 * 1024)
            throw new InvalidDataException("Image file exceeds the size limit.");

        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnDemand);
        // ICO files can contain several resolutions: select the highest usable frame.
        var frame = (decoder is IconBitmapDecoder
            ? decoder.Frames.Where(f => f.PixelWidth <= 4096 && f.PixelHeight <= 4096)
                .OrderByDescending(f => Math.Min(f.PixelWidth, f.PixelHeight)).FirstOrDefault()
            : decoder.Frames.FirstOrDefault());
        if (frame == null || frame.PixelWidth < 1 || frame.PixelHeight < 1 ||
            frame.PixelWidth > 4096 || frame.PixelHeight > 4096)
            throw new InvalidDataException("Unsupported image dimensions.");

        double scale = Math.Min(1.0, (double)MaxSide / Math.Max(frame.PixelWidth, frame.PixelHeight));
        BitmapSource bitmap = scale < 1 ? new TransformedBitmap(frame, new ScaleTransform(scale, scale)) : frame;
        // Normalize to 32-bit straight alpha, preserving transparent PNG/ICO edges.
        if (bitmap.Format != PixelFormats.Bgra32)
            bitmap = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = new MemoryStream();
        encoder.Save(output);
        string encoded = Convert.ToBase64String(output.ToArray());
        if (encoded.Length > MaxEncodedLength) throw new InvalidDataException("Encoded image exceeds the size limit.");
        return encoded;
    }

    public static BitmapSource? Decode(string? png)
    {
        if (string.IsNullOrEmpty(png) || png.Length > MaxEncodedLength) return null;
        try
        {
            using var stream = new MemoryStream(Convert.FromBase64String(png));
            var decoder = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnDemand);
            var frame = decoder.Frames[0];
            if (frame.PixelWidth < 1 || frame.PixelHeight < 1 ||
                frame.PixelWidth > MaxSide || frame.PixelHeight > MaxSide) return null;
            // Materialize the pixels before disposing the stream.
            var bitmap = new WriteableBitmap(frame);
            bitmap.Freeze();
            return bitmap;
        }
        catch { return null; }
    }
}
