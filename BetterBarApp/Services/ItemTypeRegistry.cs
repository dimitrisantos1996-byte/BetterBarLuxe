using BetterBarApp.Models;

namespace BetterBarApp.Services;

public record ItemTypeInfo(string Key, string DisplayName, Func<BarItem> Factory);

public static class ItemTypeRegistry
{
    private static readonly List<ItemTypeInfo> _types =
    [
        new(ItemTypes.Launcher,    "App Shortcuts",     () => new LauncherItem()),
        new(ItemTypes.TaskButtons, "Running Apps", () => new TaskButtonsItem()),
        new(ItemTypes.Separator,   "Separator",    () => new SeparatorItem()),
        new(ItemTypes.StartButton, "Windows / Start11 Button", () => new StartButtonItem
        {
            MenuMode = StartMenuMode.WindowsKey,
            DisplayName = "Windows / Start11 Button",
        }),
        new(ItemTypes.Clock,       "Clock",        () => new ClockItem()),
        new(ItemTypes.SystemMonitor, "System Monitor", () => new SystemMonitorItem()),
        new(ItemTypes.AudioControl,  "Audio Control",  () => new AudioControlItem()),
        new(ItemTypes.SystemTray,    "System Tray",    () => new SystemTrayItem()),
        new(ItemTypes.Power,         "Power",          () => new PowerItem()),
        new(ItemTypes.ShowDesktop, "Show Desktop", () => new ShowDesktopItem()),
        new(ItemTypes.Media, "Media Player", () => new MediaItem()),
        new(ItemTypes.Clipboard, "Clipboard History", () => new ClipboardItem()),
        new(ItemTypes.Weather,       "Weather",        () => new WeatherItem()),
    ];

    public static IReadOnlyList<ItemTypeInfo> Types => _types;
}
