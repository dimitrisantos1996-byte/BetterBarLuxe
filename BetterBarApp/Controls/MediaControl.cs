using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BetterBarApp.Models;
using BetterBarApp.Services;
using BetterBarApp.Windows;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace BetterBarApp.Controls;

/// <summary>Uses the Windows global media session selected by the OS. No player process,
/// audio capture, polling loop or independent media engine.</summary>
public sealed class MediaControl : UserControl
{
    private readonly MediaItem _item;
    private readonly StackPanel _host;
    private readonly Image _artwork;
    private bool _openingPlayer;
    private readonly TextBlock _title, _artist;
    private readonly Button _previous, _play, _next;
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private int _lifetime, _revision;
    private bool _active, _queued, _refreshing, _commandPending;
    private bool _metadataPending, _sessionPending;
    private const ulong MaxArtworkBytes = 4 * 1024 * 1024;

    public MediaControl(MediaItem item, bool vertical)
    {
        _item = item;
        _host = new StackPanel { Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        int margin = Math.Clamp(item.Margin,0,20);
        _host.Margin = vertical ? new Thickness(0,margin,0,margin) : new Thickness(margin,0,margin,0);
        _artwork = new Image { Width = Math.Clamp(item.ArtworkSize,12,100), Height = Math.Clamp(item.ArtworkSize,12,100),
            Stretch = Stretch.Uniform, Margin = new Thickness(2), VerticalAlignment = VerticalAlignment.Center };
        if (item.ShowArtwork)
        {
            // Same artwork dimensions; a transparent button keeps the existing
            // layout and also supports keyboard/accessibility activation.
            if(item.ArtworkAction==MediaArtworkAction.None) _host.Children.Add(_artwork);
            else
            {
                var artworkButton=new Button { Content=_artwork,Padding=new Thickness(0),BorderThickness=new Thickness(0),
                    Background=Brushes.Transparent,ToolTip="Open mini-player",Focusable=false,Cursor=System.Windows.Input.Cursors.Hand };
                artworkButton.SetResourceReference(StyleProperty,"BarIconButton");
                System.Windows.Automation.AutomationProperties.SetName(artworkButton,"Open media player");
                artworkButton.Click+=async (_,_)=>await OpenPlayer(_item.ArtworkAction);
                _host.Children.Add(artworkButton);
            }
        }
        _title = MakeText(12, true);
        _artist = MakeText(10, false);
        if (item.ShowText && !vertical)
        {
            var text = new StackPanel { Width = Math.Clamp(item.TextWidth,50,400), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3,0,3,0) };
            text.Children.Add(_title); text.Children.Add(_artist);
            if (item.TextAction == MediaArtworkAction.None) _host.Children.Add(text);
            else
            {
                // One click target for both title and artist, including the
                // surrounding text area, with the same size as passive text.
                var textButton = new Button
                {
                    Content=text, Padding=new Thickness(0), BorderThickness=new Thickness(0),
                    Background=Brushes.Transparent, Focusable=false,
                    HorizontalContentAlignment=HorizontalAlignment.Left,
                    VerticalContentAlignment=VerticalAlignment.Center,
                    Cursor=System.Windows.Input.Cursors.Hand,
                    ToolTip=item.TextAction == MediaArtworkAction.Source ? "Open source app" : "Open mini-player"
                };
                textButton.SetResourceReference(StyleProperty,"BarIconButton");
                System.Windows.Automation.AutomationProperties.SetName(textButton,"Media track and artist action");
                textButton.Click+=async (_,_)=>await OpenPlayer(_item.TextAction);
                _host.Children.Add(textButton);
            }
        }
        _previous = MakeButton("⏮", "Previous track", s => s.TrySkipPreviousAsync().AsTask());
        _play = MakeButton("▶", "Play or pause", s => s.TryTogglePlayPauseAsync().AsTask());
        _next = MakeButton("⏭", "Next track", s => s.TrySkipNextAsync().AsTask());
        _host.Children.Add(_previous); _host.Children.Add(_play); _host.Children.Add(_next);
        Content = _host;
        SetIdle();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private async Task OpenPlayer(MediaArtworkAction action)
    {
        if(action==MediaArtworkAction.None || _openingPlayer || _session is not { } session) return;
        _openingPlayer=true;
        try { await MediaIntegrations.OpenAsync(action,session,this,_title.Text,_artist.Text,_artwork.Source); }
        catch { }
        finally { _openingPlayer=false; }
    }

    private static TextBlock MakeText(int size, bool bold)
    {
        var text = new TextBlock { FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis };
        text.SetResourceReference(TextBlock.ForegroundProperty, "TaskBtnFg");
        return text;
    }
    private Button MakeButton(string glyph, string name, Func<GlobalSystemMediaTransportControlsSession, Task<bool>> action)
    {
        int size = Math.Clamp(_item.ButtonSize,16,64);
        var button = new Button { Content = glyph, Width = size, Height = size, Padding = new Thickness(0),
            FontSize = Math.Max(10,size * 0.55), ToolTip = name, Focusable = false };
        button.SetResourceReference(StyleProperty,"BarIconButton");
        System.Windows.Automation.AutomationProperties.SetName(button,name);
        button.Click += async (_, _) =>
        {
            if (_session is not { } session || _commandPending) return;
            _commandPending = true;
            try { await action(session); } catch { }
            finally { _commandPending = false; QueueRefresh(false); }
        };
        return button;
    }
    private async void OnLoaded(object sender, RoutedEventArgs args)
    {
        if (_active) return;
        _active = true;
        int lifetime = ++_lifetime;
        try
        {
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            if (!_active || lifetime != _lifetime) return;
            _manager = manager;
            _manager.CurrentSessionChanged += ManagerChanged;
            QueueRefresh(true,true);
        }
        catch { if (_active && lifetime == _lifetime) SetIdle(); }
    }
    private void OnUnloaded(object sender, RoutedEventArgs args)
    {
        _active = false; ++_lifetime; ++_revision;
        _metadataPending=_sessionPending=false;
        if (_manager != null) _manager.CurrentSessionChanged -= ManagerChanged;
        _manager = null;
        Bind(null);
        _artwork.Source = null;
    }
    private void ManagerChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args) => QueueRefresh(true,true);
    private void PropertiesChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args) => QueueRefresh(true);
    private void PlaybackChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args) => QueueRefresh(false);

    private void Bind(GlobalSystemMediaTransportControlsSession? session)
    {
        if (ReferenceEquals(_session,session)) return;
        if (_session != null)
        {
            _session.MediaPropertiesChanged -= PropertiesChanged;
            _session.PlaybackInfoChanged -= PlaybackChanged;
        }
        _session = session;
        if (_session != null)
        {
            _session.MediaPropertiesChanged += PropertiesChanged;
            _session.PlaybackInfoChanged += PlaybackChanged;
        }
    }

    private void QueueRefresh(bool metadata=true,bool sessionChanged=false)
    {
        if (!Dispatcher.CheckAccess())
        {
            if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(new Action(()=>QueueRefresh(metadata,sessionChanged)));
            return;
        }
        if (!_active) return;
        if(metadata || sessionChanged) { ++_revision; _metadataPending=true; }
        _sessionPending|=sessionChanged;
        ScheduleRefresh();
    }
    private void ScheduleRefresh()
    {
        if(_queued || _refreshing || !_active) return;
        _queued=true;
        Dispatcher.BeginInvoke(new Action(async () =>
        {
            _queued=false;
            if(!_active) return;
            _refreshing=true;
            bool metadata=_metadataPending, sessionChanged=_sessionPending;
            _metadataPending=_sessionPending=false;
            int revision=_revision,lifetime=_lifetime;
            try { await Refresh(revision,lifetime,metadata,sessionChanged); }
            finally
            {
                _refreshing=false;
                if(_metadataPending || _sessionPending) ScheduleRefresh();
                else if(_active) RefreshPlayback();
            }
        }));
    }
    private bool IsCurrent(int revision,int lifetime) => _active && revision==_revision && lifetime==_lifetime;
    private void RefreshPlayback()
    {
        try
        {
            if(_session==null) { SetIdle(); return; }
            var playback=_session.GetPlaybackInfo();
            var controls=playback?.Controls;
            bool playing=playback?.PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            _play.Content=playing?"Ⅱ":"▶";
            _previous.IsEnabled=controls?.IsPreviousEnabled==true;
            _play.IsEnabled=controls?.IsPlayPauseToggleEnabled==true;
            _next.IsEnabled=controls?.IsNextEnabled==true;
            SetVisible(true);
        }
        catch { }
    }
    private async Task Refresh(int revision,int lifetime,bool metadata,bool sessionChanged)
    {
        try
        {
            if(sessionChanged)
            {
                Bind(_manager?.GetCurrentSession());
                _artwork.Source=null;
                _title.Text="Media"; _artist.Text="";
            }
            var session=_session;
            if(session==null) { SetIdle(); return; }
            RefreshPlayback();
            // Playback events only update button state, not album artwork.
            if(!metadata) return;
            var properties=await session.TryGetMediaPropertiesAsync();
            if(!IsCurrent(revision,lifetime)) return;
            _title.Text=string.IsNullOrWhiteSpace(properties.Title)?"Media":properties.Title;
            _artist.Text=properties.Artist??"";
            ToolTip=string.Join(" — ",new[]{_title.Text,_artist.Text}.Where(s=>!string.IsNullOrWhiteSpace(s)));
            BitmapSource? image=null;
            if(_item.ShowArtwork && properties.Thumbnail!=null)
                image=await ReadArtwork(properties.Thumbnail,Math.Clamp(_item.ArtworkSize,12,100));
            // Keep the prior artwork until its replacement has decoded.
            if(IsCurrent(revision,lifetime)) _artwork.Source=image;
        }
        catch
        {
            if(IsCurrent(revision,lifetime)) RefreshPlayback();
        }
    }

    internal static async Task<BitmapSource?> ReadArtwork(IRandomAccessStreamReference reference, int size)
    {
        try
        {
            using var stream = await reference.OpenReadAsync();
            if (stream.Size == 0 || stream.Size > MaxArtworkBytes) return null;
            using var reader = new DataReader(stream.GetInputStreamAt(0));
            uint length = await reader.LoadAsync((uint)stream.Size);
            if (length != stream.Size) return null;
            var bytes = new byte[(int)length]; reader.ReadBytes(bytes);
            using var buffer = new MemoryStream(bytes);
            var image = new BitmapImage();
            image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = size * 2; image.StreamSource = buffer; image.EndInit();
            image.Freeze(); return image;
        }
        catch { return null; }
    }

    private void SetIdle()
    {
        _title.Text = "No media"; _artist.Text = ""; _artwork.Source = null; _play.Content = "▶";
        _previous.IsEnabled = _play.IsEnabled = _next.IsEnabled = false;
        ToolTip = "No active Windows media session";
        SetVisible(!_item.HideWhenIdle);
    }
    private void SetVisible(bool visible)
    {
        // Keep the control loaded even when idle so its event subscriptions remain active.
        var desired = visible ? Visibility.Visible : Visibility.Collapsed;
        if (_host.Visibility == desired) return;
        _host.Visibility = desired;
        BarItemsPanel.InvalidateForChild(this);
    }
}
