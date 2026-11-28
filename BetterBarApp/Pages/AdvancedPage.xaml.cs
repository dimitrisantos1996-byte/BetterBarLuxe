using System.Windows;
using System.Windows.Controls;
using BetterBarApp.Services;
using BetterBarApp.Windows;

namespace BetterBarApp.Pages;

public partial class AdvancedPage : Page
{
    private bool _renderModeReady;

    public AdvancedPage()
    {
        InitializeComponent();
        PageScrolling.Attach(PageScroll, GetType().Name);
        StartupToggle.IsChecked    = StartupService.IsEnabled;
        HideTaskbarToggle.IsChecked = AppPrefs.HideNativeTaskbar;
        Start11CompatibilityToggle.IsChecked = AppPrefs.Start11CompatibilityPatch;
        MonitorMoveToggle.IsChecked = AppPrefs.MonitorMoveButton;
        AdaptiveFullscreenToggle.IsChecked = AppPrefs.AdaptiveFullscreenPerformance;
        CursorMonitorToggle.IsChecked = AppPrefs.OpenWindowsOnCursorMonitor;
        RenderingModeCombo.SelectedIndex = (int)AppPrefs.RenderingMode;
        SpotifyMediaIntegrationToggle.IsChecked=AppPrefs.SpotifyMediaIntegration;
        XenonMediaIntegrationToggle.IsChecked=AppPrefs.XenonMediaIntegration;
        ChromeMediaIntegrationToggle.IsChecked=AppPrefs.ChromeMediaIntegration;
        EdgeMediaIntegrationToggle.IsChecked=AppPrefs.EdgeMediaIntegration;
        FirefoxMediaIntegrationToggle.IsChecked=AppPrefs.FirefoxMediaIntegration;
        BraveMediaIntegrationToggle.IsChecked=AppPrefs.BraveMediaIntegration;
        MediaMiniPlayerTopmostToggle.IsChecked=AppPrefs.MediaMiniPlayerTopmost;
        MediaFallbackCombo.SelectedIndex=(int)AppPrefs.MediaIntegrationFallback;
        MediaIntegrationStatus.Text=MediaIntegrations.LastStatus;
        _renderModeReady = true;
        RefreshResources();
        RefreshStart11Status();
        RefreshQuickSettingsStatus();
        InitUpdateCard();
    }

    private void MediaFallback_Changed(object sender,SelectionChangedEventArgs e) => MediaIntegrations_Changed(sender,e);
    private void MediaIntegrations_Changed(object sender,RoutedEventArgs e)
    {
        if(!_renderModeReady) return;
        AppPrefs.SpotifyMediaIntegration=SpotifyMediaIntegrationToggle.IsChecked==true;
        AppPrefs.XenonMediaIntegration=XenonMediaIntegrationToggle.IsChecked==true;
        AppPrefs.ChromeMediaIntegration=ChromeMediaIntegrationToggle.IsChecked==true;
        AppPrefs.EdgeMediaIntegration=EdgeMediaIntegrationToggle.IsChecked==true;
        AppPrefs.FirefoxMediaIntegration=FirefoxMediaIntegrationToggle.IsChecked==true;
        AppPrefs.BraveMediaIntegration=BraveMediaIntegrationToggle.IsChecked==true;
        AppPrefs.MediaMiniPlayerTopmost=MediaMiniPlayerTopmostToggle.IsChecked==true;
        AppPrefs.MediaIntegrationFallback=(BetterBarApp.Models.MediaFallback)Math.Clamp(MediaFallbackCombo.SelectedIndex,0,2);
        AppPrefs.Save();
    }
    private async void TestMediaIntegration_Click(object sender,RoutedEventArgs e)
    {
        if(sender is FrameworkElement button) button.IsEnabled=false;
        try
        {
            var manager=await global::Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var session=manager.GetCurrentSession();
            MediaIntegrationStatus.Text=session==null?"No active Windows media session.":
                MediaIntegrations.Describe(session.SourceAppUserModelId);
        }
        catch { MediaIntegrationStatus.Text="Windows media session is unavailable."; }
        finally { if(sender is FrameworkElement control) control.IsEnabled=true; }
    }

    private void AdaptiveFullscreen_Toggled(object sender, RoutedEventArgs e)
    {
        AppPrefs.AdaptiveFullscreenPerformance = AdaptiveFullscreenToggle.IsChecked == true;
        AppPrefs.Save();
    }

    private void CursorMonitor_Toggled(object sender, RoutedEventArgs e)
    {
        AppPrefs.OpenWindowsOnCursorMonitor = CursorMonitorToggle.IsChecked == true;
        AppPrefs.Save();
        if (AppPrefs.OpenWindowsOnCursorMonitor) CursorWindowPlacement.Enable();
        else CursorWindowPlacement.Disable();
    }

    private void RenderingMode_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_renderModeReady || RenderingModeCombo.SelectedIndex < 0) return;
        AppPrefs.RenderingMode = (BblRenderingMode)RenderingModeCombo.SelectedIndex;
        AppPrefs.Save();
    }

    private void RenderingRestart_Click(object sender, RoutedEventArgs e) => RestartService.Restart();
    private void Resources_Click(object sender, RoutedEventArgs e) => RefreshResources();

    private void RefreshResources()
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        const double mib = 1024.0 * 1024;
        ResourceSummary.Text = $"Working set: {process.WorkingSet64 / mib:F1} MiB · Private commit: {process.PrivateMemorySize64 / mib:F1} MiB\n" +
            $"Managed heap: {GC.GetTotalMemory(false) / mib:F1} MiB · WPF tier: {System.Windows.Media.RenderCapability.Tier >> 16}\n" +
            $"PID {process.Id} · Handles: {process.HandleCount} · Threads: {process.Threads.Count}\n" +
            $"GC committed: {GC.GetGCMemoryInfo().TotalCommittedBytes / mib:F1} MiB · Allocated lifetime: {GC.GetTotalAllocatedBytes(false) / mib:F1} MiB\n" +
            $"Blur captures: {PanelBackdropCapture.Counters.Captures:N0} · Uploads: {PanelBackdropCapture.Counters.Uploads:N0} · Unchanged: {PanelBackdropCapture.Counters.Unchanged:N0} · Fallbacks: {PanelBackdropCapture.Counters.Fallbacks:N0}\n" +
            CursorWindowPlacement.Diagnostics + "\n" +
            "Fullscreen throttling: " + (AppPrefs.AdaptiveFullscreenPerformance ?
                string.Join(", ",ScreenService.Screens.Where(s=>AdaptivePerformance.IsFullscreenOn(s.Number)).Select(s=>s.Label).DefaultIfEmpty("no foreground fullscreen display")) : "disabled") + "\n" +
            "GPU memory: see Task Manager Details (dedicated/shared GPU memory).";
    }

    private void InitUpdateCard()
    {
        // Always show which version is running.
        UpdateVersion.Text = UpdateService.IsInstalled
            ? $"Installed version {UpdateService.CurrentVersion}"
            : "Running from source — no installed version";

        if (!UpdateService.IsInstalled)
        {
            // Running unpackaged (e.g. `dotnet run`) — there's nothing to update.
            UpdateStatus.Text = "Updates apply only to the installed app. This copy isn't managed by the installer.";
            UpdateButton.IsEnabled = false;
            return;
        }

        if (UpdateService.UpdateReady)
        {
            // A background check already downloaded an update this session.
            ShowReady(UpdateService.ReadyVersion);
            return;
        }

        UpdateStatus.Text = "Check GitHub for a newer version.";
    }

    private void ShowReady(string? version)
    {
        UpdateStatus.Text = $"Version {version} is ready. Restart BBL to finish updating.";
        UpdateButton.Content = "Restart to update";
        UpdateButton.IsEnabled = true;
    }

    private async void Update_Click(object sender, RoutedEventArgs e)
    {
        // If an update is already staged (from this click or the startup check), apply + restart.
        if (UpdateService.UpdateReady)
        {
            if (!UpdateService.ApplyAndRestart())
                UpdateStatus.Text = "Could not start the updater. BBL is still running; try again.";
            return;
        }

        UpdateButton.IsEnabled = false;
        UpdateStatus.Text = "Checking for updates…";

        var result = await UpdateService.CheckAndDownloadAsync();

        if (result.Version != null)
        {
            ShowReady(result.Version);
        }
        else
        {
            UpdateStatus.Text = result.Message;
            UpdateButton.IsEnabled = true;
        }
    }

    private void Startup_Toggled(object sender, RoutedEventArgs e) =>
        StartupService.SetEnabled(StartupToggle.IsChecked == true);

    private void HideTaskbar_Toggled(object sender, RoutedEventArgs e)
    {
        bool hide = HideTaskbarToggle.IsChecked == true;
        AppPrefs.HideNativeTaskbar = hide;
        AppPrefs.Save();
        // Apply immediately.
        if (hide) TaskbarHider.HideAll();
        else      TaskbarHider.ShowAll();
    }

    private void MonitorMoveDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        try { System.Windows.Clipboard.SetText(MonitorMoveService.Diagnostics); } catch { }
    }

    private void MonitorMove_Toggled(object sender, RoutedEventArgs e)
    {
        AppPrefs.MonitorMoveButton = MonitorMoveToggle.IsChecked == true;
        AppPrefs.Save();
        if (AppPrefs.MonitorMoveButton) MonitorMoveService.Enable();
        else MonitorMoveService.Disable();
    }

    private void Start11Compatibility_Toggled(object sender, RoutedEventArgs e)
    {
        bool enabled = Start11CompatibilityToggle.IsChecked == true;
        AppPrefs.Start11CompatibilityPatch = enabled;
        AppPrefs.Save();
        // The patch is independent of Settings' visible monitor-identification labels.
        if (enabled)
            Start11MenuIntegration.Enable();
        else
            Start11MenuIntegration.Disable();
        RefreshStart11Status();
    }

    private void RefreshStart11Status() => Start11Status.Text = Start11MenuIntegration.Status;

    private void Start11Capture_Click(object sender, RoutedEventArgs e)
    {
        Start11MenuIntegration.Capture(() => RefreshStart11Status());
        RefreshStart11Status();
    }

    private void Start11Approve_Click(object sender, RoutedEventArgs e)
    {
        var candidate = Start11MenuIntegration.CandidateDescription;
        if (candidate != null && MessageBox.Show(Window.GetWindow(this)!,
            "Only approve if the actual Start11 menu was open during capture.\n\n" + candidate,
            "Confirm Start11 menu", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            Start11MenuIntegration.ApproveCapture();
        RefreshStart11Status();
    }

    private void Start11Reset_Click(object sender, RoutedEventArgs e)
    {
        Start11MenuIntegration.ResetCalibration();
        RefreshStart11Status();
    }

    private void Start11Diagnostics_Click(object sender, RoutedEventArgs e)
    {
        try { System.Windows.Clipboard.SetText(Start11MenuIntegration.Diagnostics); } catch { }
        RefreshStart11Status();
    }

    private void RefreshQuickSettingsStatus() => QuickSettingsStatus.Text = QuickSettingsPositioning.Status;

    private void QuickSettingsCapture_Click(object sender, RoutedEventArgs e)
    {
        QuickSettingsPositioning.Capture(RefreshQuickSettingsStatus);
        RefreshQuickSettingsStatus();
    }

    private void QuickSettingsApprove_Click(object sender, RoutedEventArgs e)
    {
        var candidate = QuickSettingsPositioning.CandidateDescription;
        if (candidate != null && MessageBox.Show(Window.GetWindow(this)!,
            "Only approve if the actual Windows Quick Settings panel was open during capture.\n\n" + candidate,
            "Confirm Quick Settings", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            QuickSettingsPositioning.ApproveCapture();
        RefreshQuickSettingsStatus();
    }

    private void QuickSettingsReset_Click(object sender, RoutedEventArgs e)
    {
        QuickSettingsPositioning.ResetCalibration();
        RefreshQuickSettingsStatus();
    }

    private void QuickSettingsDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        try { System.Windows.Clipboard.SetText(QuickSettingsPositioning.Diagnostics); } catch { }
        RefreshQuickSettingsStatus();
    }

    private void LayoutDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var sb = new System.Text.StringBuilder("BBL read-only layout diagnostics\r\n");
            foreach (var screen in System.Windows.Forms.Screen.AllScreens)
                sb.AppendLine($"display={screen.DeviceName}; primary={screen.Primary}; bounds={screen.Bounds}; work={screen.WorkingArea}");
            foreach (var panel in PanelManager.LivePanels())
                sb.AppendLine(panel.DescribeLayout());
            System.Windows.Clipboard.SetText(sb.ToString());
        }
        catch (Exception ex)
        {
            MessageBox.Show("Could not copy layout diagnostics: " + ex.Message, "BBL");
        }
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        new ExportConfigWindow { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Filter = ConfigTransferService.FileFilter,
            Title = "Import configuration",
        };
        if (dlg.ShowDialog() != true) return;

        var bundle = ConfigTransferService.Read(dlg.FileName);
        if (bundle == null)
        {
            MessageBox.Show(Window.GetWindow(this)!, "That file isn't a valid BBL configuration.",
                "BBL", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        new ImportConfigWindow(bundle) { Owner = Window.GetWindow(this) }.ShowDialog();
    }
}
