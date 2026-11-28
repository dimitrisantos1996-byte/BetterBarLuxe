using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using BetterBarApp.Controls;
using BetterBarApp.Services;
using Windows.Media.Control;

namespace BetterBarApp.Windows;

/// <summary>A single on-demand mini-player bound to the clicked media session.
/// No independent playback, process, or background polling when closed.</summary>
internal sealed class MediaMiniPlayerWindow : Window
{
    private static MediaMiniPlayerWindow? _current;
    private readonly GlobalSystemMediaTransportControlsSession _session;
    private readonly Image _art;
    private readonly TextBlock _title,_artist,_time;
    private readonly Button _previous,_play,_next,_source;
    private readonly Slider _progress;
    private readonly DispatcherTimer _timer=new(){Interval=TimeSpan.FromSeconds(1)};
    private bool _closed,_loading,_pending,_updating,_command;
    private int _revision;

    public static void Open(GlobalSystemMediaTransportControlsSession session,FrameworkElement anchor,
        string title,string artist,ImageSource? artwork)
    {
        _current?.Close();
        var window=new MediaMiniPlayerWindow(session,title,artist,artwork);
        _current=window;
        window.SourceInitialized+=(_,_)=>FlyoutPlacement.MoveToAnchorMonitor(window,anchor);
        window.ContentRendered+=(_,_)=>{ if(anchor.IsLoaded) try { FlyoutPlacement.Place(window,anchor,8); } catch { } };
        window.Show();
    }

    private MediaMiniPlayerWindow(GlobalSystemMediaTransportControlsSession session,string title,string artist,ImageSource? artwork)
    {
        _session=session;
        Title="BBL · Now playing"; Width=360; SizeToContent=SizeToContent.Height;
        ResizeMode=ResizeMode.NoResize; WindowStyle=WindowStyle.ToolWindow; ShowInTaskbar=false;
        ShowActivated=false; Topmost=AppPrefs.MediaMiniPlayerTopmost;
        WindowStartupLocation=WindowStartupLocation.Manual; Left=-10000; Top=-10000;
        SetResourceReference(BackgroundProperty,"ApplicationBackgroundBrush");
        var body=new StackPanel { Margin=new Thickness(14) };
        var row=new DockPanel { LastChildFill=true };
        _art=new Image { Source=artwork,Width=88,Height=88,Stretch=Stretch.Uniform,Margin=new Thickness(0,0,12,0) };
        DockPanel.SetDock(_art,Dock.Left); row.Children.Add(_art);
        var details=new StackPanel { VerticalAlignment=VerticalAlignment.Center };
        _title=new TextBlock { Text=title,FontWeight=FontWeights.SemiBold,FontSize=16,TextWrapping=TextWrapping.Wrap,MaxHeight=44,TextTrimming=TextTrimming.CharacterEllipsis };
        _artist=new TextBlock { Text=artist,FontSize=12,TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(0,3,0,0) };
        details.Children.Add(_title); details.Children.Add(_artist); row.Children.Add(details); body.Children.Add(row);
        var buttons=new StackPanel { Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,10,0,0) };
        _previous=Command("⏮","Previous",()=>session.TrySkipPreviousAsync().AsTask());
        _play=Command("▶","Play / pause",()=>session.TryTogglePlayPauseAsync().AsTask());
        _next=Command("⏭","Next",()=>session.TrySkipNextAsync().AsTask());
        buttons.Children.Add(_previous); buttons.Children.Add(_play); buttons.Children.Add(_next); body.Children.Add(buttons);
        _progress=new Slider { Minimum=0,Maximum=1,IsEnabled=false,Margin=new Thickness(0,10,0,0),IsMoveToPointEnabled=true };
        _progress.ValueChanged+=(_,_)=>{ if(!_updating) _time.Text=Format(TimeSpan.FromSeconds(_progress.Value)); };
        _progress.PreviewMouseLeftButtonUp+=async (_,_)=>await Seek();
        _progress.KeyUp+=async (_,e)=>{ if(e.Key is System.Windows.Input.Key.Left or System.Windows.Input.Key.Right or System.Windows.Input.Key.Home or System.Windows.Input.Key.End) await Seek(); };
        body.Children.Add(_progress);
        _time=new TextBlock { FontSize=11,HorizontalAlignment=HorizontalAlignment.Center };
        body.Children.Add(_time);
        var footer=new DockPanel { Margin=new Thickness(0,10,0,0) };
        var pin=new CheckBox { Content="Always on top",IsChecked=Topmost,VerticalAlignment=VerticalAlignment.Center };
        pin.Click+=(_,_)=>Topmost=pin.IsChecked==true;
        DockPanel.SetDock(pin,Dock.Right); footer.Children.Add(pin);
        _source=new Button { Content="Open source app",Padding=new Thickness(7,3,7,3),HorizontalAlignment=HorizontalAlignment.Left };
        _source.Click+=(_,_)=>{ if(!MediaIntegrations.OpenSource(session.SourceAppUserModelId,_title.Text)) _source.Content="Source window unavailable"; };
        footer.Children.Add(_source); body.Children.Add(footer);
        Content=body;
        Loaded+=(_,_)=>{ _session.MediaPropertiesChanged+=Metadata; _session.PlaybackInfoChanged+=Playback; _session.TimelinePropertiesChanged+=Timeline;
            _timer.Tick+=(_,_)=>RefreshState(); _timer.Start(); QueueMetadata(); RefreshState(); };
        Closed+=(_,_)=>{ _closed=true; ++_revision; _timer.Stop(); _session.MediaPropertiesChanged-=Metadata; _session.PlaybackInfoChanged-=Playback;
            _session.TimelinePropertiesChanged-=Timeline; if(ReferenceEquals(_current,this)) _current=null; };
    }

    private Button Command(string glyph,string label,Func<Task<bool>> action)
    {
        var button=new Button { Content=glyph,ToolTip=label,Width=48,Height=34,Margin=new Thickness(4,0,4,0),FontSize=16 };
        System.Windows.Automation.AutomationProperties.SetName(button,label);
        button.Click+=async (_,_)=>{ if(_command||_closed) return; _command=true;
            try { await action(); } catch { } finally { _command=false; RefreshState(); } };
        return button;
    }
    private void Dispatch(Action action)
    {
        if(_closed || Dispatcher.HasShutdownStarted) return;
        if(Dispatcher.CheckAccess()) action(); else Dispatcher.BeginInvoke(action);
    }
    private void Metadata(GlobalSystemMediaTransportControlsSession sender,MediaPropertiesChangedEventArgs args)=>Dispatch(QueueMetadata);
    private void Playback(GlobalSystemMediaTransportControlsSession sender,PlaybackInfoChangedEventArgs args)=>Dispatch(RefreshState);
    private void Timeline(GlobalSystemMediaTransportControlsSession sender,TimelinePropertiesChangedEventArgs args)=>Dispatch(RefreshState);
    private async void QueueMetadata()
    {
        if(_closed) return;
        ++_revision; _pending=true;
        if(_loading) return;
        _loading=true;
        try
        {
            while(_pending&&!_closed)
            {
                _pending=false; int version=_revision;
                try
                {
                    var p=await _session.TryGetMediaPropertiesAsync();
                    if(_closed || version!=_revision) continue;
                    _title.Text=string.IsNullOrWhiteSpace(p.Title)?"Media":p.Title;
                    _artist.Text=p.Artist??"";
                    var image=p.Thumbnail==null?null:await MediaControl.ReadArtwork(p.Thumbnail,160);
                    if(!_closed && version==_revision) _art.Source=image;
                }
                catch { }
            }
        }
        finally { _loading=false; }
    }

    private void RefreshState()
    {
        if(_closed) return;
        try
        {
            var playback=_session.GetPlaybackInfo(); var controls=playback?.Controls;
            bool playing=playback?.PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            _play.Content=playing?"Ⅱ":"▶";
            _previous.IsEnabled=controls?.IsPreviousEnabled==true;
            _play.IsEnabled=controls?.IsPlayPauseToggleEnabled==true;
            _next.IsEnabled=controls?.IsNextEnabled==true;
            var timeline=_session.GetTimelineProperties();
            double length=Math.Max(0,(timeline.EndTime-timeline.StartTime).TotalSeconds);
            _progress.IsEnabled=length>0 && controls?.IsPlaybackPositionEnabled==true;
            if(_progress.IsMouseCaptureWithin || _command) return;
            double elapsed=(timeline.Position-timeline.StartTime).TotalSeconds;
            if(playing && timeline.LastUpdatedTime!=default)
                elapsed+=Math.Clamp((DateTimeOffset.UtcNow-timeline.LastUpdatedTime).TotalSeconds,0,86400)*(playback?.PlaybackRate??1);
            elapsed=Math.Clamp(elapsed,0,length);
            _updating=true;
            try { _progress.Maximum=Math.Max(1,length); _progress.Value=elapsed; _time.Text=length>0?$"{Format(TimeSpan.FromSeconds(elapsed))} / {Format(TimeSpan.FromSeconds(length))}":"Live / duration unavailable"; }
            finally { _updating=false; }
        }
        catch { _previous.IsEnabled=_play.IsEnabled=_next.IsEnabled=_progress.IsEnabled=false; }
    }

    private async Task Seek()
    {
        if(_closed||_command||!_progress.IsEnabled) return;
        _command=true;
        try
        {
            var timeline=_session.GetTimelineProperties();
            var position=timeline.StartTime+TimeSpan.FromSeconds(_progress.Value);
            if(position<timeline.MinSeekTime || position>timeline.MaxSeekTime) return;
            await _session.TryChangePlaybackPositionAsync(position.Ticks);
        }
        catch { }
        finally { _command=false; RefreshState(); }
    }
    private static string Format(TimeSpan value)=>value.TotalHours>=1?$"{(int)value.TotalHours}:{value.Minutes:00}:{value.Seconds:00}":$"{(int)value.TotalMinutes}:{value.Seconds:00}";
}
