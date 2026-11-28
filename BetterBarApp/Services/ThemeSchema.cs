namespace BetterBarApp.Services;

public enum ThemeKeyKind { Color, CornerRadius }

/// <summary>One editable entry of a theme palette.</summary>
public sealed record ThemeKey(string Key, string Display, ThemeKeyKind Kind, string Group, string Description = "");

/// <summary>
/// The full set of palette keys a theme defines, in editor display order and grouped. This is the
/// single source of truth for what the theme editor exposes and what ThemeService reads/writes;
/// it mirrors the keys in Themes/Dark.xaml &amp; Light.xaml.
/// </summary>
public static class ThemeSchema
{
    public static IReadOnlyList<ThemeKey> Keys { get; } =
    [
        new("PanelBackground", "Taskbar background", ThemeKeyKind.Color, "Taskbar", "Base colour for solid, transparent and blurred bars. In blur mode, tint strength controls how much of this colour appears."),
        new("TaskButtonCornerRadius", "Running app button corner radius", ThemeKeyKind.CornerRadius, "Taskbar", "Rounds the running app buttons; zero gives square corners."),
        new("TaskBtnFg", "Taskbar and popup text", ThemeKeyKind.Color, "Taskbar", "Default text for running apps, clocks, weather, menus and supported glyphs. Individual items may override it."),
        new("TaskBtnHoverBg", "Button hover background", ThemeKeyKind.Color, "Taskbar", "Background when hovering over taskbar buttons and shared popup items."),
        new("TaskBtnActiveBg", "Focused app background", ThemeKeyKind.Color, "Taskbar", "Background of the active app button and selected or pressed shared menu controls."),
        new("TaskBtnUnselectedAccent", "Unfocused app indicator", ThemeKeyKind.Color, "Taskbar", "Small running-app indicator for apps that are not focused, unless overridden per item."),
        new("PanelSeparator", "Taskbar and menu dividers", ThemeKeyKind.Color, "Taskbar", "Divider lines on bars and in shared menus."),
        new("Accent", "Global accent / focused app indicator", ThemeKeyKind.Color, "Accent", "Focused app indicator, selection highlights and accent controls; no longer controls taskbar blur tint."),
        new("AccentHover", "Accent button hover", ThemeKeyKind.Color, "Accent", "Hover colour for accent-styled buttons."),
        new("AccentPress", "Accent button pressed", ThemeKeyKind.Color, "Accent", "Pressed colour for accent-styled buttons."),
        new("StartMenuBg", "Popup and menu background", ThemeKeyKind.Color, "Popups and BBL Start menu", "Background of BBL Start, context menus, calendar and weather popups."),
        new("StartMenuBorder", "Popup and menu border", ThemeKeyKind.Color, "Popups and BBL Start menu", "Outline of BBL menus and supported flyouts."),
        new("StartMenuFieldBg", "BBL search field background", ThemeKeyKind.Color, "Popups and BBL Start menu", "Built-in Start search field and user avatar background; does not theme Windows Start or Start11."),
        new("WindowBg", "Dialog and settings background", ThemeKeyKind.Color, "Dialogs and settings", "Main themed window background."),
        new("SurfaceBg", "Secondary control background", ThemeKeyKind.Color, "Dialogs and settings", "Cards, dropdowns and other secondary themed surfaces."),
        new("CtrlBorder", "Control outlines", ThemeKeyKind.Color, "Dialogs and settings", "Borders around themed controls such as text boxes and dropdowns."),
        new("TextPrimary", "Main interface text", ThemeKeyKind.Color, "Dialogs and settings", "Primary labels and text in themed settings and dialogs."),
        new("TextSecondary", "Secondary interface text", ThemeKeyKind.Color, "Dialogs and settings", "Descriptions, secondary labels and some disabled text."),
        new("ItemHover", "List item hover background", ThemeKeyKind.Color, "Dialogs and settings", "Background of themed list and dropdown items under the pointer."),
        new("ItemSelected", "Selected item background", ThemeKeyKind.Color, "Dialogs and settings", "Background of selected list and dropdown items."),
    ];

    public static ThemeKey? Find(string key)
    {
        foreach (var k in Keys) if (k.Key == key) return k;
        return null;
    }
}
