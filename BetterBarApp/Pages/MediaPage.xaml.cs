using System.Windows;
using System.Windows.Controls;
using BetterBarApp.Models;
using BetterBarApp.Services;
using BetterBarApp.Windows;

namespace BetterBarApp.Pages;

public partial class MediaPage : Page
{
    private readonly MediaItem? _item;
    private readonly BarDefinition? _def;
    private bool _loaded;
    public MediaPage()
    {
        var context = SettingsWindow.TakeContext() as ItemEditContext;
        _item = context?.Item as MediaItem;
        _def = context?.Definition;
        InitializeComponent();
        PageScrolling.Attach(PageScroll, GetType().Name);
        if (_item != null)
        {
            HideWhenIdleBox.IsChecked = _item.HideWhenIdle;
            ShowArtworkBox.IsChecked = _item.ShowArtwork;
            ArtworkActionBox.SelectedIndex=(int)_item.ArtworkAction;
            TextActionBox.SelectedIndex=(int)_item.TextAction;
            ShowTextBox.IsChecked = _item.ShowText;
            ArtworkSizeBox.Value = _item.ArtworkSize;
            TextWidthBox.Value = _item.TextWidth;
            ButtonSizeBox.Value = _item.ButtonSize;
            MarginBox.Value = _item.Margin;
        }
        _loaded = true;
    }
    private void ArtworkAction_Changed(object sender,SelectionChangedEventArgs e) => Changed(sender,e);
    private void Changed(object sender, RoutedEventArgs e)
    {
        if (!_loaded || _item == null) return;
        _item.HideWhenIdle = HideWhenIdleBox.IsChecked == true;
        _item.ShowArtwork = ShowArtworkBox.IsChecked == true;
        _item.ArtworkAction=(MediaArtworkAction)Math.Clamp(ArtworkActionBox.SelectedIndex,0,3);
        if (TextActionBox.SelectedIndex is >= 0 and <= 3)
            _item.TextAction=(MediaArtworkAction)TextActionBox.SelectedIndex;
        _item.ShowText = ShowTextBox.IsChecked == true;
        _item.ArtworkSize = ArtworkSizeBox.Value;
        _item.TextWidth = TextWidthBox.Value;
        _item.ButtonSize = ButtonSizeBox.Value;
        _item.Margin = MarginBox.Value;
        SettingsService.Save();
        if (_def != null) PanelManager.RefreshDefinition(_def);
    }
    private void Back_Click(object sender, RoutedEventArgs e) => SettingsWindow.Navigate(typeof(BarEditorPage), _def);
}
