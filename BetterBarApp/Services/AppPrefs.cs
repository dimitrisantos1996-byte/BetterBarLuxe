using System.IO;
using System.Text.Json;
using BetterBarApp.Models;

namespace BetterBarApp.Services;

public enum BblRenderingMode { Hardware, ReducedGpu, Software }

/// <summary>
/// App-level preferences that aren't tied to a single panel (e.g. the selected
/// theme). Kept in its own file so the panel list format in SettingsService
/// stays a plain array and round-trips unchanged.
/// </summary>
public static class AppPrefs
{
    private static readonly string Dir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BetterBarLuxe");

    private static readonly string FilePath = Path.Combine(Dir, "app.json");

    private static readonly JsonSerializerOptions Opts = new() { WriteIndented = true };

    /// <summary>Name of the active theme; matches a <see cref="ThemeService.ThemeInfo.Name"/>.</summary>
    public static string Theme { get; set; } = "Dark";
    public static BblRenderingMode RenderingMode { get; set; } = BblRenderingMode.ReducedGpu;

    /// <summary>Hide native Explorer taskbars. Opt-in by default for safer Start11 coexistence.</summary>
    public static bool HideNativeTaskbar { get; set; } = false;

    /// <summary>Intercept a solo Windows-key press for the built-in Start menu.
    /// Off by default so Windows and Start11 retain keyboard handling.</summary>
    public static bool CaptureWindowsKey { get; set; } = false;

    /// <summary>Experimental Start11 menu visibility workaround: keep a near-transparent
    /// native pixel per monitor. Existing preference/default retained for compatibility.</summary>
    public static bool Start11CompatibilityPatch { get; set; } = true;
    public static string? Start11MenuClass { get; set; }
    public static string? Start11MenuExecutable { get; set; }
    public static string? QuickSettingsClass { get; set; }
    public static string? QuickSettingsExecutable { get; set; }
    public static bool MonitorMoveButton { get; set; }
    public static bool AdaptiveFullscreenPerformance { get; set; }
    public static bool OpenWindowsOnCursorMonitor { get; set; }
    public static bool SpotifyMediaIntegration { get; set; } = true;
    public static bool XenonMediaIntegration { get; set; } = true;
    public static bool ChromeMediaIntegration { get; set; } = true;
    public static bool EdgeMediaIntegration { get; set; } = true;
    public static bool FirefoxMediaIntegration { get; set; } = true;
    public static bool BraveMediaIntegration { get; set; } = true;
    public static bool MediaMiniPlayerTopmost { get; set; } = true;
    public static BetterBarApp.Models.MediaFallback MediaIntegrationFallback { get; set; }
    public static List<ScreenAssignment> ScreenAssignments { get; set; } = new();
    public const string DefaultMonitorMoveIconColour = "#B09AAF";
    public const string DefaultMonitorMoveBackground = "#00000000";
    public static string MonitorMoveIconColour { get; set; } = DefaultMonitorMoveIconColour;
    public static string MonitorMoveBackground { get; set; } = DefaultMonitorMoveBackground;

    /// <summary>Overall taskbar background opacity, 0–100%. Separate from theme
    /// colours so a theme can be recoloured without losing the user's translucency.</summary>
    public static int TaskbarOpacity { get; set; } = 100;
    public static bool TaskbarBackdropEnabled { get; set; }
    public static int EffectiveTaskbarOpacity => PanelBackdropService.EffectiveOpacity(TaskbarBackdropEnabled, TaskbarBlur, TaskbarOpacity);

    /// <summary>Ask DWM for the Windows 11 acrylic backdrop on normal bars.
    /// Auto-hide bars use layered transparency instead of native acrylic.</summary>
    public static bool TaskbarBlur { get; set; } = false;

    /// <summary>How visible the Windows blur appears through its theme-colour
    /// overlay. Does not change Windows' fixed blur kernel radius.</summary>
    public static int TaskbarBlurVisibility { get; set; } = 75;
    /// <summary>How much of the selected theme's Accent colour covers the
    /// captured backdrop, independently of the Gaussian blur radius.</summary>
    public static int TaskbarBlurTint { get; set; } = 60;
    /// <summary>Align the blurred desktop image to screen coordinates while
    /// auto-hide animates. Capture faster only during short reveal/hide motion.</summary>
    public static bool TaskbarSmoothAutoHideBlur { get; set; } = true;
    public static int TaskbarNormalBlurFps { get; set; } = AutoHideBlurMotion.DefaultNormalFps;

    /// <summary>Non-destructive recolouring of icons rendered on BBL taskbars.
    /// Default off; existing users retain every application's original icon.</summary>
    public static bool IconTintEnabled { get; set; } = false;
    public static string IconTintColour { get; set; } = "#A78BFA";
    public static int IconTintStrength { get; set; } = 85;
    public static IconTintMode IconTintMode { get; set; } = IconTintMode.Tint;

    // ── Legacy global search config (pre per-button search) ──────────────────────
    // Search config now lives on each StartButtonItem. These fields are still loaded
    // from app.json so the one-time migration in App startup can copy old global
    // settings onto existing start buttons; they're no longer saved back.
    public static List<SearchLocation> LegacySearchLocations { get; set; } = new();
    public static bool LegacyFrecencyApps        { get; set; }
    public static bool LegacyFrecencySettings    { get; set; }
    public static bool LegacyFrecencyQuickLaunch { get; set; }
    public static bool LegacyFrecencyDocuments   { get; set; }
    /// <summary>True if app.json still carried any global search config to migrate.</summary>
    public static bool HasLegacySearchConfig { get; private set; }

    /// <summary>Tunable search scorer weights (advanced; edit app.json to change). Shared by all engines.</summary>
    public static Search.SearchWeights SearchWeights { get; set; } = new();

    private class Model
    {
        public string Theme { get; set; } = "Dark";
        public BblRenderingMode RenderingMode { get; set; } = BblRenderingMode.ReducedGpu;
        public bool HideNativeTaskbar { get; set; } = false;
        public bool CaptureWindowsKey { get; set; } = false;
        public bool Start11CompatibilityPatch { get; set; } = true;
        public string? Start11MenuClass { get; set; }
        public string? Start11MenuExecutable { get; set; }
        public string? QuickSettingsClass { get; set; }
        public string? QuickSettingsExecutable { get; set; }
        public bool MonitorMoveButton { get; set; }
        public bool AdaptiveFullscreenPerformance { get; set; }
        public bool OpenWindowsOnCursorMonitor { get; set; }
        public bool SpotifyMediaIntegration { get; set; } = true;
        public bool XenonMediaIntegration { get; set; } = true;
        public bool ChromeMediaIntegration { get; set; } = true;
        public bool EdgeMediaIntegration { get; set; } = true;
        public bool FirefoxMediaIntegration { get; set; } = true;
        public bool BraveMediaIntegration { get; set; } = true;
        public bool MediaMiniPlayerTopmost { get; set; } = true;
        public BetterBarApp.Models.MediaFallback MediaIntegrationFallback { get; set; }
        public List<ScreenAssignment> ScreenAssignments { get; set; } = new();
        public string MonitorMoveIconColour { get; set; } = DefaultMonitorMoveIconColour;
        public string MonitorMoveBackground { get; set; } = DefaultMonitorMoveBackground;
        public int TaskbarOpacity { get; set; } = 100;
        public bool? TaskbarBackdropEnabled { get; set; }
        public bool TaskbarBlur { get; set; } = false;
        public int TaskbarBlurVisibility { get; set; } = 75;
        public int TaskbarBlurTint { get; set; } = 60;
        public bool TaskbarSmoothAutoHideBlur { get; set; } = true;
        public int TaskbarNormalBlurFps { get; set; } = AutoHideBlurMotion.DefaultNormalFps;
        public bool IconTintEnabled { get; set; } = false;
        public string IconTintColour { get; set; } = "#A78BFA";
        public int IconTintStrength { get; set; } = 85;
        public IconTintMode IconTintMode { get; set; } = IconTintMode.Tint;
        // Legacy global search fields — read for migration, written as null going forward.
        public List<SearchLocation>? SearchLocations { get; set; }
        public bool FrecencyApps        { get; set; }
        public bool FrecencySettings    { get; set; }
        public bool FrecencyQuickLaunch { get; set; }
        public bool FrecencyDocuments   { get; set; }
        public Search.SearchWeights SearchWeights { get; set; } = new();
    }

    public static void Load()
    {
        if (!File.Exists(FilePath)) return;
        try
        {
            var model = JsonSerializer.Deserialize<Model>(File.ReadAllText(FilePath), Opts);
            if (model != null)
            {
                Theme = model.Theme;
                RenderingMode = Enum.IsDefined(model.RenderingMode) ? model.RenderingMode : BblRenderingMode.ReducedGpu;
                HideNativeTaskbar = model.HideNativeTaskbar;
                CaptureWindowsKey = model.CaptureWindowsKey;
                Start11CompatibilityPatch = model.Start11CompatibilityPatch;
                Start11MenuClass = model.Start11MenuClass;
                Start11MenuExecutable = model.Start11MenuExecutable;
                QuickSettingsClass = model.QuickSettingsClass;
                QuickSettingsExecutable = model.QuickSettingsExecutable;
                MonitorMoveButton = model.MonitorMoveButton;
                AdaptiveFullscreenPerformance = model.AdaptiveFullscreenPerformance;
                OpenWindowsOnCursorMonitor = model.OpenWindowsOnCursorMonitor;
                SpotifyMediaIntegration = model.SpotifyMediaIntegration;
                XenonMediaIntegration = model.XenonMediaIntegration;
                ChromeMediaIntegration = model.ChromeMediaIntegration;
                EdgeMediaIntegration = model.EdgeMediaIntegration;
                FirefoxMediaIntegration = model.FirefoxMediaIntegration;
                BraveMediaIntegration = model.BraveMediaIntegration;
                MediaMiniPlayerTopmost = model.MediaMiniPlayerTopmost;
                MediaIntegrationFallback = model.MediaIntegrationFallback;
                ScreenAssignments = (model.ScreenAssignments ?? new()).Where(a=>a != null && a.Number>=0 && !string.IsNullOrWhiteSpace(a.DeviceName)).GroupBy(a=>a.Number).Select(g=>g.First()).ToList();
                MonitorMoveIconColour = model.MonitorMoveIconColour ?? DefaultMonitorMoveIconColour;
                MonitorMoveBackground = model.MonitorMoveBackground ?? DefaultMonitorMoveBackground;
                TaskbarOpacity = Math.Clamp(model.TaskbarOpacity, 0, 100);
                TaskbarBackdropEnabled = model.TaskbarBackdropEnabled ?? PanelBackdropService.LegacyBackdropEnabled(model.TaskbarBlur, TaskbarOpacity);
                TaskbarBlur = TaskbarBackdropEnabled && model.TaskbarBlur;
                TaskbarBlurVisibility = Math.Clamp(model.TaskbarBlurVisibility, 0, 100);
                TaskbarBlurTint = Math.Clamp(model.TaskbarBlurTint, 0, 100);
                TaskbarSmoothAutoHideBlur = model.TaskbarSmoothAutoHideBlur;
                TaskbarNormalBlurFps = AutoHideBlurMotion.NormalizeNormalFps(model.TaskbarNormalBlurFps);
                IconTintEnabled = model.IconTintEnabled;
                IconTintColour = model.IconTintColour ?? "#A78BFA";
                IconTintStrength = Math.Clamp(model.IconTintStrength, 0, 100);
                IconTintMode = Enum.IsDefined(model.IconTintMode)
                    ? model.IconTintMode : IconTintMode.Tint;
                LegacySearchLocations    = model.SearchLocations ?? new();
                LegacyFrecencyApps        = model.FrecencyApps;
                LegacyFrecencySettings    = model.FrecencySettings;
                LegacyFrecencyQuickLaunch = model.FrecencyQuickLaunch;
                LegacyFrecencyDocuments   = model.FrecencyDocuments;
                HasLegacySearchConfig = LegacySearchLocations.Count > 0
                    || LegacyFrecencyApps || LegacyFrecencySettings
                    || LegacyFrecencyQuickLaunch || LegacyFrecencyDocuments;
                SearchWeights = model.SearchWeights ?? new();
            }
        }
        catch { }
    }

    public static void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            // Legacy global search fields are intentionally not written back — search
            // config now lives on each StartButtonItem (persisted via SettingsService).
            // Write a complete replacement first, then atomically rename it.
            // An interrupted write during rapid Appearance slider changes must
            // not leave a truncated app.json that resets Blur/Opacity on restart.
            string tempPath = FilePath + ".tmp";
            string serialized = JsonSerializer.Serialize(
                new Model
                {
                    Theme             = Theme,
                    RenderingMode = RenderingMode,
                    HideNativeTaskbar = HideNativeTaskbar,
                    CaptureWindowsKey = CaptureWindowsKey,
                    Start11CompatibilityPatch = Start11CompatibilityPatch,
                    Start11MenuClass = Start11MenuClass,
                    Start11MenuExecutable = Start11MenuExecutable,
                    QuickSettingsClass = QuickSettingsClass,
                    QuickSettingsExecutable = QuickSettingsExecutable,
                    MonitorMoveButton = MonitorMoveButton,
                    AdaptiveFullscreenPerformance = AdaptiveFullscreenPerformance,
                    OpenWindowsOnCursorMonitor = OpenWindowsOnCursorMonitor,
                    SpotifyMediaIntegration = SpotifyMediaIntegration,
                    XenonMediaIntegration = XenonMediaIntegration,
                    ChromeMediaIntegration = ChromeMediaIntegration,
                    EdgeMediaIntegration = EdgeMediaIntegration,
                    FirefoxMediaIntegration = FirefoxMediaIntegration,
                    BraveMediaIntegration = BraveMediaIntegration,
                    MediaMiniPlayerTopmost = MediaMiniPlayerTopmost,
                    MediaIntegrationFallback = MediaIntegrationFallback,
                    ScreenAssignments = ScreenAssignments,
                    MonitorMoveIconColour = MonitorMoveIconColour,
                    MonitorMoveBackground = MonitorMoveBackground,
                    TaskbarOpacity = Math.Clamp(TaskbarOpacity, 0, 100),
                    TaskbarBackdropEnabled = TaskbarBackdropEnabled,
                    TaskbarBlur = TaskbarBackdropEnabled && TaskbarBlur,
                    TaskbarBlurVisibility = Math.Clamp(TaskbarBlurVisibility, 0, 100),
                    TaskbarBlurTint = Math.Clamp(TaskbarBlurTint, 0, 100),
                    TaskbarSmoothAutoHideBlur = TaskbarSmoothAutoHideBlur,
                    TaskbarNormalBlurFps = AutoHideBlurMotion.NormalizeNormalFps(TaskbarNormalBlurFps),
                    IconTintEnabled = IconTintEnabled,
                    IconTintColour = IconTintColour,
                    IconTintStrength = Math.Clamp(IconTintStrength, 0, 100),
                    IconTintMode = IconTintMode,
                    SearchWeights     = SearchWeights,
                }, Opts);
            File.WriteAllText(tempPath, serialized);
            File.Move(tempPath, FilePath, overwrite: true);
        }
        catch
        {
            // Keep the last valid app.json if a write is interrupted or the
            // settings directory is temporarily unavailable. Next save retries.
        }
    }
}
