using System.Windows;
using System.Windows.Controls;
using BetterBarApp.Models;
using BetterBarApp.Services;
using BetterBarApp.Windows;

namespace BetterBarApp.Pages;

public partial class SeparatorPage : Page
{
    private readonly SeparatorItem? _item;
    private readonly BarDefinition? _def;
    private bool _loaded;

    public SeparatorPage()
    {
        var ctx = SettingsWindow.TakeContext() as ItemEditContext;
        _item = ctx?.Item as SeparatorItem;
        _def  = ctx?.Definition;
        InitializeComponent();
        PageScrolling.Attach(PageScroll, GetType().Name);

        if (_item != null)
        {
            MarginBox.Value = _item.Margin;
            VisibleBox.IsChecked = _item.Visible;
            GrowBox.IsChecked    = _item.GrowToFill;
            LockBox.IsChecked = _item.LockPosition;
            UpdateLockInfo();
        }
        _loaded = true;
    }

    private void Changed(object sender, RoutedEventArgs e)
    {
        if (!_loaded || _item == null) return;
        _item.Margin = MarginBox.Value;
        _item.Visible    = VisibleBox.IsChecked == true;
        _item.GrowToFill = GrowBox.IsChecked == true && !_item.LockPosition;
        SettingsService.Save();
        if (_def != null) PanelManager.RefreshDefinition(_def);
    }

    private void Lock_Changed(object sender, RoutedEventArgs e)
    {
        if (!_loaded || _item == null || _def == null) return;

        if (LockBox.IsChecked == true)
        {
            if (!PanelManager.TryGetSeparatorPosition(_def, _item, out double offset))
            {
                LockBox.IsChecked = false;
                MessageBox.Show(Window.GetWindow(this),
                    "Enable this bar on a monitor before locking the separator. BBL needs its current on-screen position.",
                    "BBL separator", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            _item.LockedPositionPx = Math.Round(offset, 1);
            _item.LockPosition = true;
            _item.GrowToFill = false;
            GrowBox.IsChecked = false;
            GrowBox.IsEnabled = false;
        }
        else
        {
            _item.LockPosition = false;
            GrowBox.IsEnabled = true;
        }
        UpdateLockInfo();
        SettingsService.Save();
        PanelManager.RefreshDefinition(_def);
    }

    private void Recapture_Click(object sender, RoutedEventArgs e)
    {
        if (!_loaded || _item == null || _def == null || !_item.LockPosition) return;
        if (!PanelManager.TryGetSeparatorPosition(_def, _item, out double offset))
            return;
        _item.LockedPositionPx = Math.Round(offset, 1);
        UpdateLockInfo();
        SettingsService.Save();
        PanelManager.RefreshDefinition(_def);
    }

    private void UpdateLockInfo()
    {
        if (_item == null) return;
        RecaptureButton.IsEnabled = _item.LockPosition;
        GrowBox.IsEnabled = !_item.LockPosition;
        LockPositionText.Text = _item.LockPosition
            ? $"Locked at {_item.LockedPositionPx:0.#} px from the start of the bar."
            : "Follows normal bar layout.";
    }

    private void Back_Click(object sender, RoutedEventArgs e) =>
        SettingsWindow.Navigate(typeof(BarEditorPage), _def);
}
