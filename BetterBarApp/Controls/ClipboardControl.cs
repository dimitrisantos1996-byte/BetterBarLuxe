using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BetterBarApp.Models;
using BetterBarApp.Services;

namespace BetterBarApp.Controls;

public sealed class ClipboardControl : UserControl
{
    private readonly ClipboardItem _item;
    private readonly bool _vertical;
    private readonly Button _toggle;
    private readonly ScrollViewer _scroll;
    private readonly StackPanel _clips;
    private bool _expanded;
    public ClipboardControl(ClipboardItem item, bool vertical)
    {
        _item = item;
        _vertical = vertical;
        ClipToBounds = true;
        var dock = new DockPanel { LastChildFill = true, ClipToBounds = true };
        _toggle = new Button { Padding = new Thickness(0), Content = "📋", Focusable = false,
            ToolTip = "Clipboard history (text, this BBL session only)" };
        _toggle.SetResourceReference(StyleProperty,"BarIconButton");
        System.Windows.Automation.AutomationProperties.SetName(_toggle,"Toggle clipboard history");
        if (vertical) _toggle.Height = Math.Clamp(item.ButtonSize,8,100);
        else _toggle.Width = Math.Clamp(item.ButtonSize,8,100);
        DockPanel.SetDock(_toggle, vertical ? Dock.Top : Dock.Left);
        dock.Children.Add(_toggle);
        _clips = new StackPanel { Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal };
        _scroll = new ScrollViewer { Content = _clips, Visibility = Visibility.Collapsed,
            HorizontalScrollBarVisibility = vertical ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = vertical ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Disabled,
            CanContentScroll = false, ClipToBounds = true, Focusable = false };
        if (vertical) _scroll.MaxHeight = Math.Clamp(item.ExpandedSize,40,1600);
        else _scroll.MaxWidth = Math.Clamp(item.ExpandedSize,40,1600);
        _scroll.PreviewMouseWheel += (_, e) =>
        {
            if (vertical) _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset - e.Delta);
            else _scroll.ScrollToHorizontalOffset(_scroll.HorizontalOffset - e.Delta);
            e.Handled = true;
        };
        dock.Children.Add(_scroll);
        Content = dock;
        _toggle.Click += (_, _) =>
        {
            _expanded = !_expanded;
            _scroll.Visibility = _expanded ? Visibility.Visible : Visibility.Collapsed;
            if (_expanded) Refresh();
            else _clips.Children.Clear();
            BarItemsPanel.InvalidateForChild(this);
        };
        _toggle.MouseRightButtonUp += (_, e) =>
        {
            var menu = BarItemMenu.Create(this, _toggle);
            if (Window.GetWindow(this) is Windows.PanelWindow pw)
            {
                menu.Items.Add(BarItemMenu.MakeConfigureItem(this,pw.Definition,item));
                menu.Items.Add(BarItemMenu.MakePositionItem(this,pw.Definition,item));
            }
            BarItemMenu.AddCommand(this,menu,"Clear BBL clipboard history", ClipboardHistory.Clear);
            menu.IsOpen = true;
            e.Handled = true;
        };
        Loaded += (_, _) => { ClipboardHistory.Subscribe(Refresh, item.HistoryLimit); Refresh(); };
        Unloaded += (_, _) => { ClipboardHistory.Unsubscribe(Refresh); _clips.Children.Clear(); };
    }

    private void Refresh()
    {
        if (!_expanded) return;
        _clips.Children.Clear();
        var values = ClipboardHistory.Snapshot(_item.HistoryLimit);
        if (values.Length == 0)
        {
            var empty = new TextBlock { Text = ClipboardHistory.Available ? "No clips yet" : "Clipboard unavailable",
                TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4,0,4,0) };
            empty.SetResourceReference(TextBlock.ForegroundProperty,"TaskBtnFg");
            if (_vertical) empty.MaxHeight = Math.Clamp(_item.ClipSize,16,400);
            else empty.MaxWidth = Math.Clamp(_item.ClipSize,16,400);
            _clips.Children.Add(empty);
        }
        foreach (var value in values)
        {
            var text = new TextBlock { Text = ClipboardHistoryBuffer.Preview(value),
                TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap,
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
            var button = new Button { Content = text, Padding = new Thickness(4,1,4,1), Focusable = false,
                ToolTip = "Click to copy this clip", ClipToBounds = true,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(1) };
            button.SetResourceReference(StyleProperty,"BarIconButton");
            if (_vertical)
            {
                button.Height = Math.Clamp(_item.ClipSize,16,400);
                // StackPanel receives the bar's finite cross-axis width.
                text.MaxWidth = Math.Max(1, _toggle.ActualWidth - 10);
            }
            else
            {
                button.MaxWidth = Math.Clamp(_item.ClipSize,16,400);
                text.MaxWidth = Math.Max(1, button.MaxWidth-10);
            }
            button.Click += (_, _) =>
            {
                if (!ClipboardHistory.Copy(value)) button.ToolTip = "Clipboard busy; click again to retry";
            };
            _clips.Children.Add(button);
        }
        BarItemsPanel.InvalidateForChild(this);
    }
}
