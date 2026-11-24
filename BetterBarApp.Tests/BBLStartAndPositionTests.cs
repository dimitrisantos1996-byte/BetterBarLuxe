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
    public void Existing_Start_button_defaults_to_BBL_icon()
    {
        var restored = JsonSerializer.Deserialize<StartButtonItem>("{}");
        Assert.NotNull(restored);
        Assert.Equal(StartButtonIconKind.Bbl, restored.ButtonIcon);
        Assert.Empty(restored.CustomIconPng);
    }

    [Theory]
    [InlineData(StartButtonIconKind.Bbl)]
    [InlineData(StartButtonIconKind.Windows)]
    [InlineData(StartButtonIconKind.Grid)]
    [InlineData(StartButtonIconKind.Menu)]
    [InlineData(StartButtonIconKind.Circle)]
    [InlineData(StartButtonIconKind.Custom)]
    public void Start_button_icon_and_embedded_image_survive_clone(StartButtonIconKind kind)
    {
        var source = new StartButtonItem { ButtonIcon = kind, CustomIconPng = "aW1hZ2U=", CustomIconName = "test.png" };
        var clone = Assert.IsType<StartButtonItem>(SettingsService.CloneItem(source));
        Assert.Equal(kind, clone.ButtonIcon);
        Assert.Equal(source.CustomIconPng, clone.CustomIconPng);
        Assert.Equal(source.CustomIconName, clone.CustomIconName);
    }

    [Fact]
    public void Malformed_start_icon_data_falls_back()
        => Assert.Null(StartButtonIcons.Decode("not base64"));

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
    [Fact]
    public void Task_buttons_previews_and_vertical_spacing_round_trip()
    {
        var original = new TaskButtonsItem
        {
            ShowWindowPreviews = false,
            HorizontalSpacing = 11,
            VerticalSpacing = 19,
        };
        var clone = Assert.IsType<TaskButtonsItem>(SettingsService.CloneItem(original));
        Assert.False(clone.ShowWindowPreviews);
        Assert.Equal(11, clone.HorizontalSpacing);
        Assert.Equal(19, clone.VerticalSpacing);
    }

    [Fact]
    public void Audio_widget_margins_round_trip_independently()
    {
        var original = new AudioControlItem
        {
            HorizontalMargin = 14,
            VerticalMargin = 7,
        };
        var clone = Assert.IsType<AudioControlItem>(SettingsService.CloneItem(original));
        Assert.Equal(14, clone.HorizontalMargin);
        Assert.Equal(7, clone.VerticalMargin);
    }

    [Fact]
    public void Preview_feature_is_enabled_for_new_task_button_items()
    {
        Assert.True(new TaskButtonsItem().ShowWindowPreviews);
    }

    [Theory]
    [InlineData(TaskButtonDisplayMode.Auto)]
    [InlineData(TaskButtonDisplayMode.IconAndText)]
    [InlineData(TaskButtonDisplayMode.IconsOnly)]
    [InlineData(TaskButtonDisplayMode.TextOnly)]
    public void Task_button_label_mode_survives_clone(TaskButtonDisplayMode mode)
    {
        var source = new TaskButtonsItem { DisplayMode = mode };
        var clone = Assert.IsType<TaskButtonsItem>(SettingsService.CloneItem(source));
        Assert.Equal(mode, clone.DisplayMode);
    }

    [Theory]
    [InlineData(StartButtonDock.Flow)]
    [InlineData(StartButtonDock.Near)]
    [InlineData(StartButtonDock.Center)]
    [InlineData(StartButtonDock.Far)]
    public void Start_dock_preference_survives_clone(StartButtonDock dock)
    {
        var source = new StartButtonItem { DockMode = dock };
        var clone = Assert.IsType<StartButtonItem>(SettingsService.CloneItem(source));
        Assert.Equal(dock, clone.DockMode);
    }

    [Fact]
    public void New_task_buttons_adapt_icons_for_vertical_bars()
        => Assert.Equal(TaskButtonDisplayMode.Auto, new TaskButtonsItem().DisplayMode);

    [Fact]
    public void Existing_Start_buttons_keep_normal_flow_without_explicit_dock()
        => Assert.Equal(StartButtonDock.Flow, new StartButtonItem().DockMode);

    [Theory]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(12)]
    [InlineData(16)]
    [InlineData(32)]
    [InlineData(64)]
    public void Task_icon_size_is_preserved_by_settings_clone(int pixels)
    {
        var original = new TaskButtonsItem { IconSize = pixels };
        var clone = Assert.IsType<TaskButtonsItem>(SettingsService.CloneItem(original));
        Assert.Equal(pixels, clone.IconSize);
    }

    [Fact]
    public void Task_width_of_ten_pixels_is_preserved()
    {
        var original = new TaskButtonsItem
        {
            MaxButtonWidth = 10,
            IconSize = 6,
            DisplayMode = TaskButtonDisplayMode.IconsOnly,
        };
        var clone = Assert.IsType<TaskButtonsItem>(SettingsService.CloneItem(original));
        Assert.Equal(10, clone.MaxButtonWidth);
        Assert.Equal(6, clone.IconSize);
        Assert.Equal(TaskButtonDisplayMode.IconsOnly, clone.DisplayMode);
    }

    [Fact]
    public void Existing_task_button_settings_keep_sixteen_pixel_icon_default()
        => Assert.Equal(16, new TaskButtonsItem().IconSize);

    [Theory]
    [InlineData(8)]
    [InlineData(12)]
    [InlineData(16)]
    [InlineData(24)]
    [InlineData(32)]
    public void System_tray_taskbar_icon_size_survives_clone(int pixels)
    {
        var source = new SystemTrayItem { IconSize = pixels };
        var clone = Assert.IsType<SystemTrayItem>(SettingsService.CloneItem(source));
        Assert.Equal(pixels, clone.IconSize);
    }

    [Fact]
    public void System_tray_default_is_small_windows_style_icon()
        => Assert.Equal(16, new SystemTrayItem().IconSize);

    [Theory]
    [InlineData(0,   0)]
    [InlineData(25,  64)]
    [InlineData(50, 128)]
    [InlineData(100, 255)]
    [InlineData(120, 255)]
    public void Taskbar_opacity_multiplies_theme_alpha(int percent, byte expectedAlpha)
    {
        var colour = System.Windows.Media.Color.FromArgb(255, 20, 40, 60);
        var effective = PanelBackdropService.WithOpacity(colour, percent);
        Assert.Equal(expectedAlpha, effective.A);
        Assert.Equal(colour.R, effective.R);
        Assert.Equal(colour.G, effective.G);
        Assert.Equal(colour.B, effective.B);
    }

    [Fact]
    public void Taskbar_alpha_combines_with_themes_existing_transparency()
    {
        var colour = System.Windows.Media.Color.FromArgb(128, 10, 20, 30);
        var effective = PanelBackdropService.WithOpacity(colour, 50);
        Assert.Equal(64, effective.A);
    }

    [Fact]
    public void Panel_background_is_exposed_as_editable_theme_colour()
    {
        var key = ThemeSchema.Find("PanelBackground");
        Assert.NotNull(key);
        Assert.Equal(ThemeKeyKind.Color, key.Kind);
    }

}
