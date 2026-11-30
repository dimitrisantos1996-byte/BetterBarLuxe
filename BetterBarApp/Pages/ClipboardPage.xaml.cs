using System.Windows;
using System.Windows.Controls;
using BetterBarApp.Models;
using BetterBarApp.Services;
using BetterBarApp.Windows;

namespace BetterBarApp.Pages;

public partial class ClipboardPage : Page
{
    private readonly ClipboardItem? _item;
    private readonly BarDefinition? _def;
    private bool _loaded;
    public ClipboardPage()
    {
        var context = SettingsWindow.TakeContext() as ItemEditContext;
        _item = context?.Item as ClipboardItem;
        _def = context?.Definition;
        InitializeComponent();
        PageScrolling.Attach(PageScroll, GetType().Name);
        if (_item != null)
        {
            LimitBox.Value = _item.HistoryLimit;
            ButtonBox.Value = _item.ButtonSize;
            ClipBox.Value = _item.ClipSize;
            ExpandedBox.Value = _item.ExpandedSize;
        }
        _loaded = true;
    }
    private void Changed(object sender, RoutedEventArgs e)
    {
        if (!_loaded || _item == null) return;
        _item.HistoryLimit = LimitBox.Value;
        _item.ButtonSize = ButtonBox.Value;
        _item.ClipSize = ClipBox.Value;
        _item.ExpandedSize = ExpandedBox.Value;
        SettingsService.Save();
        if (_def != null) PanelManager.RefreshDefinition(_def);
    }
    private void Clear_Click(object sender, RoutedEventArgs e) => ClipboardHistory.Clear();
    private void Back_Click(object sender, RoutedEventArgs e) => SettingsWindow.Navigate(typeof(BarEditorPage), _def);
}
