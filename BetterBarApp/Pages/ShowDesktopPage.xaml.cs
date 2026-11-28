using System.Windows;
using System.Windows.Controls;
using BetterBarApp.Models;
using BetterBarApp.Services;
using BetterBarApp.Windows;

namespace BetterBarApp.Pages;

public partial class ShowDesktopPage : Page
{
    private readonly ShowDesktopItem? _item;
    private readonly BarDefinition? _def;
    private bool _loaded;
    public ShowDesktopPage()
    {
        var context = SettingsWindow.TakeContext() as ItemEditContext;
        _item = context?.Item as ShowDesktopItem;
        _def = context?.Definition;
        InitializeComponent();
        PageScrolling.Attach(PageScroll, GetType().Name);
        if (_item != null)
        {
            WidthBox.Value = _item.Width;
            MarginBox.Value = _item.Margin;
            ShowIconBox.IsChecked = _item.ShowIcon;
        }
        _loaded = true;
    }
    private void Changed(object sender, RoutedEventArgs e)
    {
        if (!_loaded || _item == null) return;
        _item.Width = WidthBox.Value;
        _item.Margin = MarginBox.Value;
        _item.ShowIcon = ShowIconBox.IsChecked == true;
        SettingsService.Save();
        if (_def != null) PanelManager.RefreshDefinition(_def);
    }
    private void Back_Click(object sender, RoutedEventArgs e) => SettingsWindow.Navigate(typeof(BarEditorPage), _def);
}
