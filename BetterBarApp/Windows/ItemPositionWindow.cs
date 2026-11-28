using System.Windows;
using System.Windows.Controls;
using BetterBarApp.Controls;
using BetterBarApp.Models;
using BetterBarApp.Services;

namespace BetterBarApp.Windows;

/// <summary>One shared positioning editor for all item types. Changes are live,
/// saved through the usual settings path, with no per-widget editor duplication.</summary>
internal sealed class ItemPositionWindow : Window
{
    private readonly BarDefinition _definition;
    private readonly BarItem _item;
    private readonly PanelWindow? _preferred;
    private readonly ComboBox _anchor;
    private readonly NumericBox _offset;
    private readonly TextBlock _hint;
    private bool _ready;
    private readonly System.Windows.Threading.DispatcherTimer _applyTimer = new()
        { Interval=TimeSpan.FromMilliseconds(120) };

    public static void Open(BarDefinition definition,BarItem item,PanelWindow? preferred,Window? owner=null)
    {
        var window=new ItemPositionWindow(definition,item,preferred);
        // Never make an auto-hide appbar the modal owner. Settings is a safe owner
        // when the dialog was opened from its list; otherwise use a normal window.
        if(owner!=null && owner.IsVisible) { window.Owner=owner; window.WindowStartupLocation=WindowStartupLocation.CenterOwner; }
        else
        {
            window.WindowStartupLocation=WindowStartupLocation.Manual;
            var screen=System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position);
            var dpi=preferred!=null?System.Windows.Media.VisualTreeHelper.GetDpi(preferred):new System.Windows.DpiScale(1,1);
            window.Left=(screen.WorkingArea.Left+screen.WorkingArea.Width/2)/dpi.DpiScaleX-210;
            window.Top=(screen.WorkingArea.Top+screen.WorkingArea.Height/2)/dpi.DpiScaleY-160;
        }
        window.ShowDialog();
    }

    private ItemPositionWindow(BarDefinition definition,BarItem item,PanelWindow? preferred)
    {
        _definition=definition; _item=item; _preferred=preferred;
        Title=$"Position — {item.DisplayName}";
        Width=440; SizeToContent=SizeToContent.Height; ResizeMode=ResizeMode.NoResize;
        ShowInTaskbar=false;
        var body=new StackPanel { Margin=new Thickness(20) };
        body.Children.Add(new TextBlock { Text="Item position", FontSize=22, FontWeight=FontWeights.SemiBold, Margin=new Thickness(0,0,0,8) });
        body.Children.Add(new TextBlock { Text="Automatic preserves the item's existing flow, Start docking or separator lock. Select an edge or centre to override it.", TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,0,0,12) });
        _anchor=new ComboBox { Margin=new Thickness(0,0,0,10) };
        _anchor.Items.Add("Automatic (existing settings)");
        _anchor.Items.Add("Locked from start (left / top)");
        _anchor.Items.Add("Locked from centre");
        _anchor.Items.Add("Locked from end (right / bottom)");
        body.Children.Add(_anchor);
        body.Children.Add(new TextBlock { Text="Offset (px, at 100% scaling)", Margin=new Thickness(0,0,0,4) });
        _offset=new NumericBox { Minimum=-16000,Maximum=16000,Step=1,HorizontalAlignment=HorizontalAlignment.Left,MinWidth=150 };
        body.Children.Add(_offset);
        _hint=new TextBlock { TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,10) };
        body.Children.Add(_hint);
        var capture=new Button { Content="Capture current position",Margin=new Thickness(0,0,0,8),HorizontalAlignment=HorizontalAlignment.Left,Padding=new Thickness(10,5,10,5) };
        capture.Click+=(_,_)=>Capture(true);
        body.Children.Add(capture);
        var done=new Button { Content="Done",IsDefault=true,HorizontalAlignment=HorizontalAlignment.Right,Padding=new Thickness(18,5,18,5) };
        done.Click+=(_,_)=>Close();
        body.Children.Add(done);
        Content=body;
        _anchor.SelectedIndex=item.HasPositionOverride?(int)item.PositionAnchor:0;
        _offset.Value=item.PositionOffset;
        _anchor.SelectionChanged+=(_,_)=>AnchorChanged();
        _offset.ValueChanged+=(_,_)=>QueueApply();
        _applyTimer.Tick+=(_,_)=>{_applyTimer.Stop();Apply();};
        Closed+=(_,_)=>{if(_applyTimer.IsEnabled){_applyTimer.Stop();Apply();}};
        _ready=true; UpdateHint();
    }

    private void AnchorChanged()
    {
        if(!_ready) return;
        if(_anchor.SelectedIndex>0)
        {
            // Changing reference edge keeps the visible position rather than
            // reinterpreting the old offset and jumping across the screen.
            Capture(false);
        }
        UpdateHint(); QueueApply();
    }

    private void Capture(bool explain)
    {
        if(!PanelManager.TryGetItemPosition(_definition,_item,_preferred,out double start,out double length,out double main))
        {
            if(explain) MessageBox.Show(this,"Enable this bar on a monitor before capturing its position. You can still enter an offset manually.","BBL",MessageBoxButton.OK,MessageBoxImage.Information);
            return;
        }
        _ready=false;
        if(_anchor.SelectedIndex<=0) _anchor.SelectedIndex=1;
        var anchor=(ItemPositionAnchor)_anchor.SelectedIndex;
        double offset=anchor switch
        {
            ItemPositionAnchor.End => main-start-length,
            ItemPositionAnchor.Center => start+length/2-main/2,
            _ => start
        };
        _offset.Value=(int)Math.Clamp(Math.Round(offset),anchor==ItemPositionAnchor.Center?-16000:0,16000);
        _ready=true;
        UpdateHint(); QueueApply();
    }

    private void UpdateHint()
    {
        int index=_anchor.SelectedIndex;
        _offset.IsEnabled=index>0;
        _offset.Minimum=index==2?-16000:0;
        if(_offset.Value<_offset.Minimum) _offset.Value=_offset.Minimum;
        _hint.Text=index switch
        {
            1=>"The leading edge stays fixed. Content grows towards the end of the bar.",
            2=>"The item stays centred at this signed offset. Negative moves towards the start.",
            3=>"The trailing edge stays fixed. Content grows towards the start of the bar.",
            _=>"Existing positioning remains in effect. Select a lock to place the item directly."
        };
        if(index>0) _hint.Text+=" Grow-to-fill is suspended while locked. If items cannot fit, their allotted space is reduced.";
    }

    private void QueueApply()
    {
        if(!_ready) return;
        _applyTimer.Stop(); _applyTimer.Start();
    }
    private void Apply()
    {
        if(!_definition.Items.Contains(_item)) return;
        var anchor=(ItemPositionAnchor)Math.Clamp(_anchor.SelectedIndex,0,3);
        int offset=anchor==ItemPositionAnchor.Center?_offset.Value:Math.Max(0,_offset.Value);
        if(_item.PositionAnchor==anchor && _item.PositionOffset==offset) return;
        _item.PositionAnchor=anchor; _item.PositionOffset=offset;
        SettingsService.Save(); PanelManager.RefreshDefinition(_definition);
    }
}
