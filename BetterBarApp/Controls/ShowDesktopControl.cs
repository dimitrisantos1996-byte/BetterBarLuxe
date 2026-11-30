using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using BetterBarApp.Models;
using BetterBarApp.Services;

namespace BetterBarApp.Controls;

public sealed class ShowDesktopControl : UserControl
{
    public ShowDesktopControl(ShowDesktopItem item, bool vertical)
    {
        var glyph = new Path
        {
            Data = Geometry.Parse("M1,1 L15,1 15,11 1,11 Z M6,11 L6,14 M10,11 L10,14 M4,14 L12,14"),
            Stretch = Stretch.Uniform, Width = 13, Height = 13, StrokeThickness = 1.2,
            Visibility = item.ShowIcon ? Visibility.Visible : Visibility.Collapsed,
            VerticalAlignment = VerticalAlignment.Center
        };
        glyph.SetResourceReference(Shape.StrokeProperty, IconTintService.GlyphResource(item.BypassIconTint));
        var button = new Button { Content = glyph, Padding = new Thickness(0),
            ToolTip = "Show or restore desktop (Win+D)", Focusable = false,
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };
        button.SetResourceReference(StyleProperty, "BarIconButton");
        System.Windows.Automation.AutomationProperties.SetName(button, "Show Desktop");
        if (vertical) { Height = Math.Clamp(item.Width, 8, 100); Margin = new Thickness(0, Math.Clamp(item.Margin,0,20),0,Math.Clamp(item.Margin,0,20)); }
        else { Width = Math.Clamp(item.Width, 8, 100); Margin = new Thickness(Math.Clamp(item.Margin,0,20),0,Math.Clamp(item.Margin,0,20),0); }
        // Explorer owns the toggle/restore state; BBL never manually hides arbitrary windows.
        button.Click += (_, _) => InputSimulator.WinKeyChord(0x44);
        Content = button;
    }
}
