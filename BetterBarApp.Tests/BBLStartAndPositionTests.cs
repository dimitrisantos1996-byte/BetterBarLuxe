using System.Text.Json;
using System.Text.Json.Serialization;
using BetterBarApp.Models;
using BetterBarApp.Services;
using Xunit;

namespace BetterBarApp.Tests;

public class BblStartAndPositionTests
{
    [Theory]
    [InlineData(PanelPosition.Top)]
    [InlineData(PanelPosition.Bottom)]
    [InlineData(PanelPosition.Left)]
    [InlineData(PanelPosition.Right)]
    public void Panel_position_round_trips_as_string(PanelPosition position)
    {
        var json = JsonSerializer.Serialize(position, new JsonSerializerOptions
        {
            Converters = { new JsonStringEnumConverter() },
        });
        Assert.Equal(position.ToString(), json.Trim('"'));
        var restored = JsonSerializer.Deserialize<PanelPosition>(json, new JsonSerializerOptions
        {
            Converters = { new JsonStringEnumConverter() },
        });
        Assert.Equal(position, restored);
    }

    [Fact]
    public void New_Start_button_defaults_to_Windows_Start()
        => Assert.Equal(StartMenuMode.WindowsKey, new StartButtonItem().MenuMode);

    [Theory]
    [InlineData(StartMenuMode.WindowsKey)]
    [InlineData(StartMenuMode.CtrlEscape)]
    [InlineData(StartMenuMode.BetterBarMenu)]
    public void Start_button_menu_mode_survives_clone(StartMenuMode mode)
    {
        var source = new StartButtonItem { MenuMode = mode };
        var clone = Assert.IsType<StartButtonItem>(SettingsService.CloneItem(source));
        Assert.Equal(mode, clone.MenuMode);
    }

    [Fact]
    public void Start11_picker_entry_creates_a_native_Start_button()
    {
        var entry = Assert.Single(ItemTypeRegistry.Types, t => t.DisplayName == "Windows / Start11 Button");
        var item = Assert.IsType<StartButtonItem>(entry.Factory());
        Assert.Equal(ItemTypes.StartButton, item.TypeKey);
        Assert.Equal(StartMenuMode.WindowsKey, item.MenuMode);
    }

    [Fact]
    public void Panel_autohide_is_opt_in()
    {
        var panel = new PanelConfig();
        Assert.False(panel.AutoHide);
        panel.AutoHide = true;
        Assert.True(panel.AutoHide);
    }

    [Fact]
    public void Speaker_uses_native_quick_settings_by_default()
    {
        var item = new AudioControlItem();
        Assert.True(item.UseWindowsAudioFlyout);
        var copy = Assert.IsType<AudioControlItem>(SettingsService.CloneItem(item));
        Assert.True(copy.UseWindowsAudioFlyout);
        copy.UseWindowsAudioFlyout = false;
        var customCopy = Assert.IsType<AudioControlItem>(SettingsService.CloneItem(copy));
        Assert.False(customCopy.UseWindowsAudioFlyout);
    }
}
