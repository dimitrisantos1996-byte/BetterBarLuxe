using System.Windows;
using System.Windows.Controls;
using BetterBarApp.Models;

namespace BetterBarApp.Controls;

public partial class SeparatorControl : UserControl
{
    private const double LineThickness = 1;
    private readonly SeparatorItem _item;
    private readonly bool _verticalBar;

    public SeparatorControl(SeparatorItem item, bool verticalBar = false)
    {
        _item = item;
        _verticalBar = verticalBar;
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Line.Visibility = _item.Visible ? Visibility.Visible : Visibility.Collapsed;
        if (_verticalBar)
        {
            Line.Width = double.NaN;
            Line.Height = LineThickness;
            Line.HorizontalAlignment = HorizontalAlignment.Stretch;
            Line.VerticalAlignment = VerticalAlignment.Center;
            Line.Margin = new Thickness(6, 0, 6, 0);
        }

        if (_item.GrowToFill && (!_item.LockPosition || _item.HasRestPosition) && !_item.HasFixedPosition)
        {
            // Panel gives this a star column; fill it. The line (if visible) is
            // centered in the filled space — invisible + grow = a pure spacer.
            return;
        }

        // Content-sized: margin on each side of the (optional) line.
        double lineW = _item.Visible ? LineThickness : 0;
        if (_verticalBar) Height = 2 * _item.Margin + lineW;
        else Width = 2 * _item.Margin + lineW;
    }
}
