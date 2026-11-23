using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BetterBarApp.Services;
using Wpf.Ui.Controls;
using SymbolIcon = Wpf.Ui.Controls.SymbolIcon;

namespace BetterBarApp.Windows;

/// <summary>
/// Flyout shown above an Audio Control icon: a device picker (select the active device) and a level
/// slider. For the speaker, a short confirmation tone plays when the slider is released. Closes when
/// it loses focus or Escape is pressed.
/// </summary>
public partial class AudioFlyoutWindow : Window
{
    private static AudioFlyoutWindow? _open;
    private static FrameworkElement? _recentlyDismissedAnchor;
    private static long _recentlyDismissedTick;
    private const long DismissClickIntervalMs = 1200;

    // Mouse-down precedes Button.Click, but the popup can Deactivate before either.
    // Preserve the dismissal decision until Click instead of guessing from Click alone.
    public static bool DismissOnButtonPress(FrameworkElement anchor)
    {
        if (_open is { } open && ReferenceEquals(open._anchor, anchor))
        {
            open._closingFromButton = true;
            open.Close();
            _recentlyDismissedAnchor = null;
            return true;
        }
        if (WasDismissedByThisButton(anchor))
        {
            _recentlyDismissedAnchor = null;
            return true;
        }
        return false;
    }

    private static bool WasDismissedByThisButton(FrameworkElement anchor) =>
        ReferenceEquals(_recentlyDismissedAnchor, anchor) &&
        Environment.TickCount64 - _recentlyDismissedTick < DismissClickIntervalMs;

    private static bool PointerIsOver(FrameworkElement anchor)
    {
        if (!anchor.IsLoaded) return false;
        try
        {
            var cursor = System.Windows.Forms.Cursor.Position;
            var tl = anchor.PointToScreen(new Point(0, 0));
            var br = anchor.PointToScreen(new Point(anchor.ActualWidth, anchor.ActualHeight));
            return cursor.X >= Math.Min(tl.X, br.X) - 2 &&
                   cursor.X <= Math.Max(tl.X, br.X) + 2 &&
                   cursor.Y >= Math.Min(tl.Y, br.Y) - 2 &&
                   cursor.Y <= Math.Max(tl.Y, br.Y) + 2;
        }
        catch { return false; }
    }

    private readonly AudioEndpoint    _endpoint;
    private readonly bool             _isSpeaker;
    private readonly FrameworkElement _anchor;
    private bool _loading;
    private bool _positioned;
    private bool _closingFromButton;

    public static void ShowFor(AudioEndpoint endpoint, bool isSpeaker, FrameworkElement anchor)
    {
        // The first click opens, second click on the SAME button closes. The
        // window's Deactivated event normally fires before that second Button.Click,
        // so guard against an immediate accidental re-open.
        if (_open is { } existing && ReferenceEquals(existing._anchor, anchor))
        {
            existing.Close();
            return;
        }
        if (WasDismissedByThisButton(anchor))
        {
            _recentlyDismissedAnchor = null;
            return;
        }

        _recentlyDismissedAnchor = null;
        _open?.Close();
        var w = new AudioFlyoutWindow(endpoint, isSpeaker, anchor);
        _open = w;
        w.Show();
        w.Activate();
    }

    private AudioFlyoutWindow(AudioEndpoint endpoint, bool isSpeaker, FrameworkElement anchor)
    {
        _endpoint  = endpoint;
        _isSpeaker = isSpeaker;
        _anchor    = anchor;
        InitializeComponent();

        Left = -10000; Top = -10000; Opacity = 0;   // hidden until positioned (see OnContentRendered)
        HeaderText.Text = isSpeaker ? "Output device" : "Input device";

        Loaded      += OnLoaded;
        Deactivated += (_, _) =>
        {
            if (_closingFromButton) return;

            // If focus was lost because the pointer pressed OUR original audio button,
            // that same gesture must NOT count as a fresh request to reopen. A click
            // elsewhere should not suppress the next legitimate button click.
            if (PointerIsOver(_anchor))
            {
                _recentlyDismissedAnchor = _anchor;
                _recentlyDismissedTick = Environment.TickCount64;
            }
            else
            {
                _recentlyDismissedAnchor = null;
            }
            Close();
        };
        Closed += (_, _) =>
        {
            if (_open == this) _open = null;
        };
        KeyDown     += (_, e) => { if (e.Key == Key.Escape) Close(); };
        // A short tone confirms a speaker level change once the slider is released (Windows-style).
        LevelSlider.PreviewMouseLeftButtonUp += (_, _) => { if (_isSpeaker) AudioService.PlayTone(); };
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _loading = true;
        var devices = _endpoint.Devices();
        DeviceList.ItemsSource  = devices;
        DeviceList.SelectedItem = devices.FirstOrDefault(d => d.Id == _endpoint.DefaultId);
        LevelSlider.Value = Math.Round(_endpoint.Level * 100);
        UpdateMuteButton();
        _loading = false;
        // Positioning happens in OnContentRendered, once SizeToContent has produced the final size.
    }

    // Pre-move onto the anchor's monitor before SizeToContent measures, so the size is right on
    // mixed-DPI setups (see FlyoutPlacement). The window stays hidden (Opacity 0) until then.
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        FlyoutPlacement.MoveToAnchorMonitor(this, _anchor);
    }

    // By now SizeToContent has finalized the window size, so placement is accurate; reveal once placed.
    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        if (_positioned) return;
        _positioned = true;
        FlyoutPlacement.Place(this, _anchor, gap: 8);
        Opacity = 1;
        // Keep BBL's own flyout anchored if the source bar moves/resizes, even
        // when a monitor is reconfigured while the menu remains open.
        _anchor.LayoutUpdated += OnAnchorLayoutUpdated;
        Closed += (_, _) => _anchor.LayoutUpdated -= OnAnchorLayoutUpdated;
    }

    private long _lastPlacementTick;
    private void OnAnchorLayoutUpdated(object? sender, EventArgs e)
    {
        if (!_positioned || !IsVisible) return;
        long now = Environment.TickCount64;
        if (now - _lastPlacementTick < 90) return;
        _lastPlacementTick = now;
        FlyoutPlacement.Place(this, _anchor, gap: 8);
    }

    private void DeviceList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        if (DeviceList.SelectedItem is AudioDeviceInfo d) _endpoint.SetDefault(d.Id);
    }

    private void Level_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        _endpoint.Level = (float)(LevelSlider.Value / 100.0);
    }

    private void Mute_Click(object sender, RoutedEventArgs e)
    {
        _endpoint.Mute = !_endpoint.Mute;
        UpdateMuteButton();
    }

    private void UpdateMuteButton()
    {
        var symbol = _endpoint.Mute
            ? (_isSpeaker ? SymbolRegular.SpeakerMute24 : SymbolRegular.MicOff24)
            : (_isSpeaker ? SymbolRegular.Speaker224    : SymbolRegular.Mic24);
        MuteButton.Icon = new SymbolIcon { Symbol = symbol };
    }
}
