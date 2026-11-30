using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Media;
using BetterBarApp.Controls;
using BetterBarApp.Models;
using BetterBarApp.Services;
using ManagedShell.AppBar;
using ManagedShell.Interop;

namespace BetterBarApp.Windows;

/// <summary>
/// A single bar. Positioning, work-area reservation, multi-monitor placement and
/// DPI handling are delegated entirely to ManagedShell's <see cref="AppBarWindow"/>
/// (RetroBar's engine) — this class only owns the item content and the external
/// drag-drop / start-button hover behaviour.
/// </summary>
public partial class PanelWindow : AppBarWindow
{
    private readonly PanelConfig   _panel;   // placement: monitor + edge
    private readonly BarDefinition _def;     // content: height + items
    private IntPtr _hwnd;
    private DispatcherTimer? _blurCaptureTimer;
    private DispatcherTimer? _blurHealthTimer;
    private long _lastGoodBlurFrameMs;
    private bool _blurSessionRunning;
    private bool _captureExcluded;
    private readonly BlurCaptureRecoveryPolicy _blurRecovery = new();
    private bool _staticCaptureInProgress;
    private long _nextStaticRetryAtMs;
    private bool _blurSyncQueued;
    private int _liveAffinityChecks;
    private long _nextNormalAffinityCheckMs;
    private bool _normalCaptureInFlight;
    private int _blurGeneration;
    private PanelBackdropCapture.Workspace? _captureWorkspace;
    private WriteableBitmap? _blurBitmap;
    private ulong _lastBlurFingerprint;
    private int _unchangedBlurFrames;
    private readonly TranslateTransform _blurScreenAnchor = new();
    private bool _autoHideBlurAnimating;
    private bool _autoHideFrameSyncAttached;
    private long _autoHideFrameDeadlineMs;
    private readonly bool _layeredForBackdrop;

    // Tracks what the bar is currently laid out for, so Refresh() can tell a
    // layout change (edge/monitor/height) from an item-only change.
    private PanelPosition _registeredPosition;
    private int           _registeredHeight;
    private int           _registeredMonitor;

    public PanelWindow(PanelConfig panel, BarDefinition def)
        : base(ShellService.AppBarManager,
               ShellService.ExplorerHelper,
               ShellService.FullScreenHelper,
               ResolveScreen(panel),
               ResolveEdge(panel.Position),
               panel.AutoHide ? AppBarMode.AutoHide : AppBarMode.Normal,
               def.HeightPx)
    {
        _panel = panel;
        _def   = def;
        InitializeComponent();

        // Fully-opaque bars keep their fast non-layered HWND. Partial transparency
        // (including auto-hide) needs per-pixel alpha; native DWM acrylic instead
        // requires a non-layered HWND. Changes across modes recreate only this bar.
        _layeredForBackdrop = PanelBackdropService.NeedsLayered(panel.AutoHide);
        AllowsTransparency = _layeredForBackdrop;
        if (_layeredForBackdrop) Background = Brushes.Transparent;

        AutoHideElement = OuterGrid;
        // ManagedShell translates OuterGrid for auto-hide. The bitmap must
        // counter-translate *inside* its moving clip Canvas to remain aligned
        // with the stationary desktop, rather than sliding with the icons.
        BlurBackdropImage.RenderTransform = _blurScreenAnchor;
        // Slide one extra DIP beyond the edge to cover fractional DPI rounding.
        // The edge detector below replaces ManagedShell's visible hover strip.
        if (panel.AutoHide) AutoHideShowMargin = -1;

        Closed += (_, _) => StopCaptureBackdrop();
        ContentRendered += (_, _) =>
        {
            // WPF's first composited frame can arrive after Loaded. Reassert
            // the saved visual settings at that point, just as a slider would.
            if (!AllowClose) ApplyBackdrop();
        };
        LocationChanged += (_, _) => QueueBackdropSync();
        SizeChanged += (_, _) => QueueBackdropSync();
        IsVisibleChanged += (_, _) => QueueBackdropSync();

        ItemsHost.ItemOrientation = IsVertical(panel.Position)
            ? Orientation.Vertical : Orientation.Horizontal;

        // Let ManagedShell re-place us on display / DPI / work-area changes.
        ProcessScreenChanges = true;

        _registeredPosition = panel.Position;
        _registeredHeight   = def.HeightPx;
        _registeredMonitor  = panel.MonitorNumber;
    }

    /// <summary>WPF's AllowsTransparency flag is fixed when the HWND is created.
    /// Recreate only if a new opacity/blur choice crosses that boundary.</summary>
    public bool NeedsBackdropRecreation =>
        _layeredForBackdrop != PanelBackdropService.NeedsLayered(_panel.AutoHide);

    public void ApplyBackdrop()
    {
        var tint = PanelBackdropService.EffectiveColour();
        if (PanelBackdropService.WantsBlur(_panel.AutoHide) &&
            _layeredForBackdrop && _hwnd != IntPtr.Zero)
        {
            // This is real bitmap blur, not a transparent tint above a native
            // black DWM surface. Failure to capture leaves WORKING transparency.
            Background = Brushes.Transparent;
            OuterGrid.Background = Brushes.Transparent;
            BlurColourOverlay.Background = new SolidColorBrush(
                PanelBackdropService.BlurTint(
                    PanelBackdropService.ThemeColour(),
                    AppPrefs.TaskbarBlurTint,
                    AppPrefs.EffectiveTaskbarOpacity));
            BlurColourOverlay.Visibility = Visibility.Visible;
            EnsureBlurEffect();
            StartCaptureBackdrop();
            UpdateBlurMotionSetting();
            return;
        }

        StopCaptureBackdrop();
        BlurColourOverlay.Visibility = Visibility.Collapsed;
        var surface = new SolidColorBrush(tint);
        surface.Freeze();
        Background = _layeredForBackdrop ? Brushes.Transparent : surface;
        OuterGrid.Background = surface;
    }

    private void EnsureBlurEffect()
    {
        double radius = PanelBackdropService.BlurRadius(AppPrefs.TaskbarBlurVisibility);
        if (BlurBackdropImage.Effect is BlurEffect current && current.Radius == radius &&
            current.RenderingBias == RenderingBias.Performance) return;
        BlurBackdropImage.Effect = new BlurEffect
        {
            Radius = radius,
            RenderingBias = RenderingBias.Performance,
        };
    }

    private void StartCaptureBackdrop()
    {
        if (_blurSessionRunning)
        {
            // Crucial: changing tint/radius/theme must NOT clear a successful
            // screenshot or recreate the composition session. It can, however,
            // prompt a stalled session to retry when the user changes settings.
            if (_blurCaptureTimer?.IsEnabled != true) _blurCaptureTimer?.Start();
            QueueBackdropSync();
            return;
        }

        _blurSessionRunning = true;
        _captureWorkspace = new PanelBackdropCapture.Workspace();
        _captureExcluded = false;
        _blurRecovery.Reset();
        _nextStaticRetryAtMs = 0;
        _liveAffinityChecks = 0;
        _nextNormalAffinityCheckMs = 0;
        _lastGoodBlurFrameMs = 0;
        int generation = ++_blurGeneration;

        // This timer stays alive whether Windows allows exclusion or not.
        // The previous implementation stopped it after four bad frames and
        // NEVER retried; blur could vanish until BBL was restarted.
        _blurCaptureTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(AutoHideBlurMotion.IdleCaptureMs),
        };
        _blurCaptureTimer.Tick += (_, _) => MaintainCaptureBackdrop(generation);
        _blurCaptureTimer.Start();
        // Low-frequency Normal-priority watchdog independent of the capture
        // timer. Busy WPF rendering can starve Background-priority work,
        // particularly immediately after rebuilding widgets or at startup.
        _blurHealthTimer = new DispatcherTimer(DispatcherPriority.Normal)
        {
            Interval = TimeSpan.FromSeconds(1),
        };
        _blurHealthTimer.Tick += (_, _) => CheckBlurHealth(generation);
        _blurHealthTimer.Start();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,
            new Action(() => MaintainCaptureBackdrop(generation)));
        PanelBackdropCapture.SetStatus("Preparing persistent desktop blur…");
    }

    private void CheckBlurHealth(int generation)
    {
        if (generation != _blurGeneration || !_blurSessionRunning ||
            AllowClose || !IsLoaded || !IsVisible) return;

        if (BlurBackdropImage.Source != null)
        {
            // Reconcile the existing frame after unrelated settings/layout
            // edits without throwing it away or restarting capture.
            BlurBackdropImage.Visibility = Visibility.Visible;
            EnsureBlurEffect();
        }
        long now = Environment.TickCount64;
        if (!BlurCaptureRecoveryPolicy.NeedsHealthCapture(now, _lastGoodBlurFrameMs,
                BlurBackdropImage.Source != null, _captureExcluded))
            return;
        // MaintainCaptureBackdrop honours exclusion backoff and in-flight
        // guards. Don't restart a healthy timer or reset the retry schedule.
        MaintainCaptureBackdrop(generation);
    }

    private void StopCaptureBackdrop()
    {
        _blurGeneration++;
        _blurSessionRunning = false;
        _captureWorkspace?.Dispose();
        _captureWorkspace = null;
        _blurBitmap = null;
        _unchangedBlurFrames = 0;
        StopAutoHideFrameSync();
        _blurCaptureTimer?.Stop();
        _blurCaptureTimer = null;
        _blurHealthTimer?.Stop();
        _blurHealthTimer = null;
        _lastGoodBlurFrameMs = 0;
        _blurSyncQueued = false;
        if (_captureExcluded)
            PanelBackdropCapture.RestoreWindow(_hwnd);
        _captureExcluded = false;
        _blurRecovery.Reset();
        _nextStaticRetryAtMs = 0;
        _liveAffinityChecks = 0;
        _blurScreenAnchor.X = 0;
        _blurScreenAnchor.Y = 0;
        BlurBackdropImage.Source = null;
        BlurBackdropImage.Effect = null;
        BlurBackdropImage.Visibility = Visibility.Collapsed;
        PanelBackdropCapture.SetStatus("Blur is off");
    }

    internal bool IsPerformanceReduced => !_edgeHover && !IsMouseOver &&
        !StartBarVisibility.IsOpen && !TaskPreview.IsGroupOpenFor(this) && AdaptivePerformance.IsFullscreenOn(_panel.MonitorNumber);

    private void MaintainCaptureBackdrop(int generation)
    {
        if (generation != _blurGeneration || !_blurSessionRunning ||
            !IsLoaded || !IsVisible || _hwnd == IntPtr.Zero)
            return;

        // Keep the last good frame. Normal health/recovery resumes as soon as
        // fullscreen ends or the user interacts with this panel.
        if (IsPerformanceReduced)
        {
            UpdateBlurCaptureInterval();
            return;
        }
        UpdateBlurCaptureInterval();
        long now = Environment.TickCount64;

        // Windows may silently drop WDA_EXCLUDEFROMCAPTURE on sleep/wake,
        // monitor hot-plug or DWM reset while the same WPF HWND remains.
        // Without this check, screen sampling can capture its OWN previous
        // blur repeatedly, gradually replacing blur with a solid backdrop.
        bool checkAffinity = _captureExcluded && (_panel.AutoHide
            ? ++_liveAffinityChecks >= 10 : now >= _nextNormalAffinityCheckMs);
        if (checkAffinity)
        {
            _liveAffinityChecks = 0;
            _nextNormalAffinityCheckMs = now + 3500;
            if (!PanelBackdropCapture.IsExclusionActive(_hwnd))
            {
                _captureExcluded = false;
                _blurRecovery.OnExclusionFailed(now);
                UpdateBlurCaptureInterval();
                PanelBackdropCapture.SetStatus(
                    "Display capture changed; restoring persistent blur…");
            }
        }

        if (!_captureExcluded && _blurRecovery.CanRetry(now))
        {
            // Reapply on every recovery attempt. Display affinity can stop
            // working after an appbar move, a graphics reset or screen changes.
            _captureExcluded = PanelBackdropCapture.TryExcludeWindow(_hwnd);
            if (_captureExcluded)
            {
                _liveAffinityChecks = 0;
                _nextNormalAffinityCheckMs = now + 3500;
                _blurRecovery.OnExclusionSucceeded();
                UpdateBlurCaptureInterval();
            }
            else
                _blurRecovery.OnExclusionFailed(now);
        }

        if (_captureExcluded)
        {
            if (_staticCaptureInProgress) return;
            if (_panel.AutoHide)
                CaptureLiveBackdrop(generation, now);
            else if (!_normalCaptureInFlight && !_staticCaptureInProgress)
                CaptureNormalBackdropAsync(generation);
            return;
        }

        // Not all WPF-layered windows can use WDA_EXCLUDEFROMCAPTURE.
        // Take a one-time, unobstructed snapshot when we have no image, while
        // periodically attempting to enter live mode. A good static picture
        // remains displayed in the meantime, even across Appearance changes.
        if (BlurBackdropImage.Source != null)
        {
            PanelBackdropCapture.SetStatus(
                "Static desktop blur retained; retrying live capture…");
        }
        else if (!_staticCaptureInProgress && !_normalCaptureInFlight && now >= _nextStaticRetryAtMs)
        {
            CaptureStaticBackdrop(generation);
        }
    }

    private void CaptureLiveBackdrop(int generation, long nowMs)
    {
        if (generation != _blurGeneration || !_captureExcluded)
            return;

        var frame = _captureWorkspace?.Capture(_hwnd);
        ApplyLiveBackdropFrame(frame, generation, nowMs);
    }

    // GDI screen sampling and bitmap allocation can block the UI thread.
    // For normal bars run at most one grab per bar off-thread; skip timer
    // ticks while busy rather than queueing stale frames. The workspace buffer
    // is consumed on the dispatcher before another capture can start.
    private async void CaptureNormalBackdropAsync(int generation)
    {
        _normalCaptureInFlight = true;
        var hwnd = _hwnd;
        var workspace = _captureWorkspace;
        PanelBackdropCapture.Frame? frame = null;
        try
        {
            frame = await Task.Run(() => workspace?.Capture(hwnd));
        }
        catch { /* treat a failed grab like any other temporary capture failure */ }
        finally { _normalCaptureInFlight = false; }

        if (generation != _blurGeneration || !_blurSessionRunning ||
            !_captureExcluded || !IsLoaded || !IsVisible || _hwnd != hwnd || IsPerformanceReduced)
            return;
        ApplyLiveBackdropFrame(frame, generation, Environment.TickCount64);
    }

    private void ApplyLiveBackdropFrame(PanelBackdropCapture.Frame? frame, int generation, long nowMs)
    {
        if (generation != _blurGeneration || !_captureExcluded) return;
        if (frame != null)
        {
            // Never clear an earlier good bitmap before its replacement is
            // ready. This avoids flicker during short compositor interruptions.
            if (!TryDrawCapturedBackdrop(frame)) return;
            _blurRecovery.OnLiveFrameSucceeded();
            if (!_panel.AutoHide) UpdateBlurCaptureInterval();
            PanelBackdropCapture.SetStatus("Live desktop blur (screen sampling)");
            return;
        }

        _unchangedBlurFrames = 0;
        if (_blurRecovery.OnLiveFrameFailed(nowMs))
        {
            // Temporarily revert exclusion and keep the last valid captured
            // bitmap. The always-on timer will retry live capture with
            // exponential backoff rather than staying in a dead snapshot mode.
            PanelBackdropCapture.RestoreWindow(_hwnd);
            _captureExcluded = false;
            UpdateBlurCaptureInterval();
            if (BlurBackdropImage.Source == null &&
                !_staticCaptureInProgress && nowMs >= _nextStaticRetryAtMs)
                CaptureStaticBackdrop(generation);
            else
                PanelBackdropCapture.SetStatus(
                    "Live capture interrupted; keeping last blur while retrying…");
        }
        else
        {
            // Keep transient-failure retries at the previous low cadence, so
            // four bad frames cannot trigger recovery in just 67ms at 60 FPS.
            if (!_panel.AutoHide) UpdateBlurCaptureInterval();
            if (BlurBackdropImage.Source == null)
                PanelBackdropCapture.SetStatus("Waiting for desktop capture…");
        }
    }

    private async void CaptureStaticBackdrop(int generation)
    {
        if (_staticCaptureInProgress || generation != _blurGeneration) return;
        _staticCaptureInProgress = true;
        // Fallback requires one brief transparent frame. Throttle failures
        // to at most one attempt each 30s to avoid repeated bar flashing.
        _nextStaticRetryAtMs = Environment.TickCount64 + 30_000;
        PanelBackdropCapture.SetStatus("Capturing fallback blur snapshot…");
        double previousOpacity = Opacity;
        try
        {
            // Keep work-area reservation and window handle intact. Only
            // momentarily hide the visual surface for the screenshot.
            Opacity = 0;
            await Dispatcher.Yield(DispatcherPriority.Render);
            await Task.Delay(30);
            try { PanelBackdropCapture.DwmFlush(); } catch { }
            if (generation != _blurGeneration || !_blurSessionRunning) return;
            var frame = _captureWorkspace?.Capture(_hwnd);
            if (frame != null)
            {
                if (TryDrawCapturedBackdrop(frame))
                    PanelBackdropCapture.SetStatus(
                        "Static desktop blur; retrying live capture automatically");
            }
            else if (BlurBackdropImage.Source == null)
                PanelBackdropCapture.SetStatus(
                    "Desktop capture unavailable; automatic recovery scheduled");
        }
        catch
        {
            if (BlurBackdropImage.Source == null)
                PanelBackdropCapture.SetStatus(
                    "Desktop capture unavailable; automatic recovery scheduled");
        }
        finally
        {
            Opacity = previousOpacity;
            _staticCaptureInProgress = false;
        }
    }

    private bool TryDrawCapturedBackdrop(PanelBackdropCapture.Frame frame)
    {
        // A normal capture completes asynchronously; a monitor move or HWND
        // resize may have happened in the meantime. A failed visual update
        // is not a successful frame and must never escape the dispatcher.
        try
        {
            DrawCapturedBackdrop(frame);
            _lastGoodBlurFrameMs = Environment.TickCount64;
            return true;
        }
        catch { return false; }
    }

    private void DrawCapturedBackdrop(PanelBackdropCapture.Frame frame)
    {
        // Captures use physical screen pixels; WPF layouts use DIPs. Correct
        // both offset and dimensions for each monitor's actual DPI.
        var source = PresentationSource.FromVisual(this);
        var fromDevice = source?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        Point topLeft = PointToScreen(new Point(0, 0));
        BlurBackdropImage.Width = frame.Width * fromDevice.M11;
        BlurBackdropImage.Height = frame.Height * fromDevice.M22;
        // Canvas positions the padded bitmap relative to the physical bar
        // origin. Grid negative margins could alter measure or clip the image,
        // especially on tall thin LEFT/RIGHT placements.
        Canvas.SetLeft(BlurBackdropImage,
            (frame.Left - topLeft.X) * fromDevice.M11);
        Canvas.SetTop(BlurBackdropImage,
            (frame.Top - topLeft.Y) * fromDevice.M22);
        // A single dispatcher-owned bitmap per bar. WritePixels copies synchronously;
        // no frozen bitmap/texture allocation per capture. Geometry still updates
        // even if the pixel content is identical (e.g. monitor move).
        bool resized = _blurBitmap == null || _blurBitmap.PixelWidth != frame.PixelWidth ||
            _blurBitmap.PixelHeight != frame.PixelHeight;
        bool changed = resized || _lastBlurFingerprint != frame.Fingerprint;
        if (resized)
            _blurBitmap = new WriteableBitmap(frame.PixelWidth, frame.PixelHeight, 96, 96, PixelFormats.Bgr32, null);
        if (changed)
        {
            _blurBitmap!.WritePixels(new Int32Rect(0, 0, frame.PixelWidth, frame.PixelHeight),
                frame.Pixels, frame.PixelWidth * 4, 0);
            _lastBlurFingerprint = frame.Fingerprint;
            _unchangedBlurFrames = 0;
        }
        else _unchangedBlurFrames = Math.Min(100, _unchangedBlurFrames + 1);
        if (BlurBackdropImage.Source != _blurBitmap) BlurBackdropImage.Source = _blurBitmap;
        PanelBackdropCapture.RecordPresentation(changed);
        EnsureBlurEffect();
        BlurBackdropImage.Visibility = Visibility.Visible;
        AlignBlurImageToDesktop();
    }

    // ManagedShell's AppBarWindow animates AutoHideElement.RenderTransform
    // (not the native HWND) for its 150ms reveal / 300ms hide. With the
    // screenshot nested inside that element, an unchanged image looks like
    // wallpaper physically sliding along with the bar. Counter-translation
    // keeps it stationary in screen coordinates without a new screenshot.
    // Only subscribe to CompositionTarget.Rendering during that animation:
    // a permanent 60fps handler would waste CPU even while hidden.
    protected override void OnAutoHideAnimationBegin(bool isHiding)
    {
        base.OnAutoHideAnimationBegin(isHiding);
        if (_panel.AutoHide)
            OuterGrid.Opacity = 1; // restore before the first reveal frame
        if (!_blurSessionRunning || !_panel.AutoHide ||
            !AppPrefs.TaskbarSmoothAutoHideBlur) return;

        _autoHideBlurAnimating = true;
        _autoHideFrameDeadlineMs = Environment.TickCount64 + 1_200;
        if (!_autoHideFrameSyncAttached)
        {
            CompositionTarget.Rendering += OnAutoHideBlurFrame;
            _autoHideFrameSyncAttached = true;
        }
        UpdateBlurCaptureInterval();
        AlignBlurImageToDesktop();
        QueueBackdropSync();
    }

    protected override void OnAutoHideAnimationComplete(bool isHiding)
    {
        base.OnAutoHideAnimationComplete(isHiding);
        // Fully transparent after the slide: no residual pixels or hit-test
        // strip, even with mixed-DPI rounding. A fresh reveal restores opacity.
        if (_panel.AutoHide && isHiding && AllowAutoHide)
            OuterGrid.Opacity = 0;
        StopAutoHideFrameSync();
        AlignBlurImageToDesktop();
    }

    private void OnAutoHideBlurFrame(object? sender, EventArgs e)
    {
        if (!_autoHideBlurAnimating || !_blurSessionRunning ||
            !AppPrefs.TaskbarSmoothAutoHideBlur ||
            Environment.TickCount64 >= _autoHideFrameDeadlineMs)
        {
            StopAutoHideFrameSync();
            return;
        }
        if (!IsPerformanceReduced) AlignBlurImageToDesktop();
    }

    private void AlignBlurImageToDesktop()
    {
        double dx = 0, dy = 0;
        if (_blurSessionRunning && _panel.AutoHide &&
            AppPrefs.TaskbarSmoothAutoHideBlur &&
            OuterGrid.RenderTransform is TranslateTransform slide)
        {
            dx = AutoHideBlurMotion.CounterTranslation(slide.X);
            dy = AutoHideBlurMotion.CounterTranslation(slide.Y);
        }
        if (Math.Abs(_blurScreenAnchor.X - dx) >= 0.01)
            _blurScreenAnchor.X = dx;
        if (Math.Abs(_blurScreenAnchor.Y - dy) >= 0.01)
            _blurScreenAnchor.Y = dy;
    }

    private void UpdateBlurMotionSetting()
    {
        if (!_panel.AutoHide || !AppPrefs.TaskbarSmoothAutoHideBlur)
            StopAutoHideFrameSync();
        AlignBlurImageToDesktop();
        UpdateBlurCaptureInterval();
    }

    private void UpdateBlurCaptureInterval()
    {
        if (_blurCaptureTimer == null) return;
        int interval = _panel.AutoHide
            ? AutoHideBlurMotion.CaptureIntervalMs(true, _autoHideBlurAnimating,
                AppPrefs.TaskbarSmoothAutoHideBlur)
            : _captureExcluded && _blurRecovery.ConsecutiveFailures == 0
                ? AutoHideBlurMotion.AdaptiveNormalIntervalMs(AppPrefs.TaskbarNormalBlurFps, _unchangedBlurFrames,
                    AppPrefs.RenderingMode != BblRenderingMode.Hardware)
                : AutoHideBlurMotion.IdleCaptureMs;
        if (IsPerformanceReduced) interval = Math.Max(interval, 500);
        var value = TimeSpan.FromMilliseconds(interval);
        if (_blurCaptureTimer.Interval != value) _blurCaptureTimer.Interval = value;
    }

    private void StopAutoHideFrameSync()
    {
        _autoHideBlurAnimating = false;
        if (_autoHideFrameSyncAttached)
        {
            CompositionTarget.Rendering -= OnAutoHideBlurFrame;
            _autoHideFrameSyncAttached = false;
        }
        UpdateBlurCaptureInterval();
    }

    private void QueueBackdropSync()
    {
        if (!_blurSessionRunning || _blurSyncQueued) return;
        _blurSyncQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            _blurSyncQueued = false;
            MaintainCaptureBackdrop(_blurGeneration);
        }));
    }

    private IntPtr BackdropWindowProc(IntPtr hwnd, int message,
                                      IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message is 0x0047 or 0x0005 or 0x0018 or 0x02E0)
            QueueBackdropSync();
        return IntPtr.Zero;
    }

    private static AppBarScreen ResolveScreen(PanelConfig panel)
    {
        var info = ScreenService.ForNumber(panel.MonitorNumber);
        if (info != null)
        {
            var match = AppBarScreen.FromAllScreens().FirstOrDefault(s => s.DeviceName == info.DeviceName);
            if (match != null) return match;
        }
        return AppBarScreen.FromPrimaryScreen();
    }

    private readonly ContextMenuHold _contextMenus = new();

    internal void TrackContextMenu(ContextMenu menu)
    {
        if (!_panel.AutoHide) return;
        menu.Opened += (_, _) =>
        {
            _contextMenus.Open(menu);
            RefreshAutoHideState();
        };
        menu.Closed += (_, _) =>
        {
            _contextMenus.Close(menu);
            RefreshAutoHideState();
        };
    }

    internal void HoldForNativeTrayMenu(uint threadId)
    {
        if (!_panel.AutoHide || threadId == 0) return;
        _contextMenus.BeginNative(threadId, Environment.TickCount64);
        RefreshAutoHideState();
    }

    /// <summary>Re-evaluate the originating auto-hide bar as menus and flyouts open or close.</summary>
    public void RefreshAutoHideState()
    {
        if (AppBarMode == AppBarMode.AutoHide)
            OnPropertyChanged("AllowAutoHide");
    }

    private DispatcherTimer? _edgeHoverTimer;
    private bool _edgeHover;

    private void StartEdgeHover()
    {
        if (!_panel.AutoHide || _edgeHoverTimer != null) return;
        _edgeHoverTimer = new DispatcherTimer(DispatcherPriority.Normal)
        {
            Interval = TimeSpan.FromMilliseconds(40),
        };
        _edgeHoverTimer.Tick += (_, _) => UpdateEdgeHover();
        _edgeHoverTimer.Start();
        UpdateEdgeHover();
    }

    private void UpdateEdgeHover()
    {
        if (AllowClose || !IsLoaded || !IsVisible || _hwnd == IntPtr.Zero) return;
        var cursor = System.Windows.Forms.Cursor.Position;
        var rect = System.Drawing.Rectangle.FromLTRB(WindowRect.Left, WindowRect.Top,
            WindowRect.Right, WindowRect.Bottom);
        // Full-screen concession can lower the HWND. Edge detection must
        // remain independent of its z-order, otherwise it can never reveal.
        bool hover = AutoHideEdgeTrigger.IsAtEdge(rect, cursor, _panel.Position);
        if (hover && (!Topmost || !_edgeHover))
        {
            // Use WPF and Win32 directly rather than a ManagedShell callback.
            Topmost = true;
            RaiseAutoHideWindow(_hwnd, new IntPtr(-1), 0, 0, 0, 0,
                0x0013); // SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE
        }
        bool previous = AllowAutoHide;
        // Check only the explicitly clicked tray owner's native menu loop;
        // no global menu polling when there is no pending/active tray menu.
        if (_contextMenus.NativeThread != 0)
            _contextMenus.UpdateNative(Environment.TickCount64,
                ContextMenuHold.IsNativeMenuActive(_contextMenus.NativeThread));
        _edgeHover = hover;
        if (previous != AllowAutoHide)
            OnPropertyChanged("AllowAutoHide");
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowPos")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool RaiseAutoHideWindow(IntPtr hwnd, IntPtr insertAfter,
        int x, int y, int width, int height, uint flags);

    private void StopEdgeHover()
    {
        _edgeHoverTimer?.Stop();
        _edgeHoverTimer = null;
        _edgeHover = false;
        _contextMenus?.Clear();
    }

    protected override bool ShouldAllowAutoHide()
    {
        if (_edgeHover || _contextMenus?.IsHeld == true || StartBarVisibility.IsOpen || TaskPreview.IsGroupOpenFor(this) || !base.ShouldAllowAutoHide()) return false;
        // During the AppBarWindow base constructor ItemsHost is not initialized yet.
        if (ItemsHost == null) return true;
        return !ItemsHost.Children.OfType<SystemTrayControl>().Any(x => x.IsOverflowOpen);
    }

    private static bool IsVertical(PanelPosition position) =>
        position is PanelPosition.Left or PanelPosition.Right;

    private static AppBarEdge ResolveEdge(PanelPosition pos) => pos switch
    {
        PanelPosition.Top => AppBarEdge.Top,
        PanelPosition.Bottom => AppBarEdge.Bottom,
        PanelPosition.Left => AppBarEdge.Left,
        PanelPosition.Right => AppBarEdge.Right,
        _ => AppBarEdge.Bottom,
    };

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        // RESERVE FIRST, on an empty bar. The appbar handshake (ABM_SETPOS) runs on this UI thread's
        // message pump; if we build the items first, constructing heavy controls (and starting their
        // live timers / per-frame rendering) jams the pump exactly when the reservation needs it, and
        // the OS never shrinks the work area. So we confirm/retry the reservation while the bar is still
        // empty and the pump is free, THEN fill the bar.
        EnsureReserved();
        ApplyBackdrop();
        StartEdgeHover();

        // Build items STAGGERED — one per Background-priority dispatcher pass — so heavy item creation
        // never competes with the reservation handshake or the other bars coming up. This is the
        // "reserve first, then stagger the rest" loading sequence.
        BuildItemControls(staggered: true);

        // Pointer-over-the-bar re-hides the (auto-hidden) Explorer taskbar. The reveal only happens when
        // the cursor is at this screen edge — i.e. on/over the bar — so this catches it at the moment it
        // matters, from a non-starved input event, instead of waiting on ManagedShell's Background-priority
        // timer. Throttled. See TaskbarHider.Reassert for why this is needed.
        MouseEnter += (_, _) => ReassertTaskbar();
        MouseMove  += (_, _) => ReassertTaskbar();
    }

    private int _lastReassertTick;

    private void ReassertTaskbar()
    {
        int now = Environment.TickCount;
        if (now - _lastReassertTick < 250) return;   // at most ~4 cheap Win32 calls/sec while over the bar
        _lastReassertTick = now;
        TaskbarHider.Reassert();
    }

    // Explorer may reset the work area when its taskbar is hidden, a monitor
    // changes, or Explorer restarts. Check after the message has finished
    // rather than calling ABM_SETPOS re-entrantly from WM_SETTINGCHANGE.
    protected override IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        var result = base.WndProc(hwnd, msg, wParam, lParam, ref handled);
        if (AppBarMode == AppBarMode.Normal && ProcessScreenChanges && !AllowClose)
        {
            if (msg == AppBarWorkArea.TaskbarCreatedMessage && msg != 0)
            {
                _restoreAppBarRegistration = true;
                QueueReservationCheck();
            }
            else if ((msg == (int)NativeMethods.WM.SETTINGCHANGE &&
                      wParam == (IntPtr)NativeMethods.SPI.SETWORKAREA) ||
                     msg is 0x007E or 0x02E0) // WM_DISPLAYCHANGE / WM_DPICHANGED
                QueueReservationCheck();
        }
        return result;
    }

    // Normal taskbars reserve work area via Explorer's AppBar protocol, NOT
    // by moving/resizing other apps or modifying their window styles.
    // A cheap native monitor query stays active so a late reset is recoverable.
    private DispatcherTimer? _reserveTimer;
    private bool _reservationCheckQueued;
    private bool _restoreAppBarRegistration;
    private int _reserveAttempts;
    private long _nextReserveAttemptMs;

    private void EnsureReserved()
    {
        if (AppBarMode != AppBarMode.Normal || AllowClose) return;
        if (_reserveTimer == null)
        {
            _reserveTimer = new DispatcherTimer(DispatcherPriority.Normal)
            {
                Interval = TimeSpan.FromSeconds(1),
            };
            _reserveTimer.Tick += (_, _) => CheckReservation();
            _reserveTimer.Start();
        }
        QueueReservationCheck();
    }

    private void QueueReservationCheck()
    {
        if (_reservationCheckQueued || _hwnd == IntPtr.Zero || AllowClose) return;
        _reservationCheckQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
        {
            _reservationCheckQueued = false;
            CheckReservation();
        }));
    }

    private void CheckReservation()
    {
        if (AllowClose || !IsLoaded || _hwnd == IntPtr.Zero ||
            AppBarMode != AppBarMode.Normal) return;

        if (!_restoreAppBarRegistration &&
            AppBarWorkArea.IsReserved(_hwnd, _panel.Position))
        {
            _reserveAttempts = 0;
            _nextReserveAttemptMs = 0;
            return;
        }

        long now = Environment.TickCount64;
        if (!_restoreAppBarRegistration && now < _nextReserveAttemptMs) return;
        bool register = _restoreAppBarRegistration || _reserveAttempts == 2 ||
                        (_reserveAttempts > 2 && _reserveAttempts % 5 == 0);
        _restoreAppBarRegistration = false;
        _reserveAttempts++;
        _nextReserveAttemptMs = now + (_reserveAttempts <= 3 ? 1000 : 5000);
        try
        {
            // ManagedShell tracks registered HWNDs in memory. After Explorer
            // restarts this list can be stale even though UpdatePosition runs.
            // ABM_NEW on the SAME HWND repairs missing shell-side registration;
            // if still registered, Explorer simply rejects the duplicate.
            if (register) AppBarWorkArea.TryRestoreRegistration(_hwnd);
            UpdatePosition();
        }
        catch { /* retry with bounded cadence; never alter global work area */ }
    }

    private void StopReservationChecks()
    {
        _reserveTimer?.Stop();
        _reserveTimer = null;
        _restoreAppBarRegistration = false;
    }

    /// <summary>The leftmost Start Button control on this bar, if any (items are built left-to-right).</summary>
    internal IEnumerable<StartButtonControl> FindNativeStartButtons() =>
        ItemsHost.Children.OfType<StartButtonControl>().Where(b => b.IsNativeStart);

    public Controls.StartButtonControl? FindStartButton()
    {
        foreach (var child in ItemsHost.Children)
            if (child is Controls.StartButtonControl sb) return sb;
        return null;
    }

    /// <summary>This bar's placement (monitor / edge), used to rank Start Buttons across panels.</summary>
    public PanelConfig Panel => _panel;

    // ── Source init: register the external (OLE) drop target ─────────────────────
    // ManagedShell's base OnSourceInitialized creates the HWND and registers the
    // AppBar; we then hook our drag-drop on top of the now-valid handle.
    private PanelDropTarget? _nativeDropTarget;
    private bool _dropRegistered;

    protected override void OnSourceInitialized(object sender, EventArgs e)
    {
        // Let ManagedShell's AppBar registration run and settle FIRST, exactly as RetroBar does —
        // nothing of ours touches this handshake synchronously.
        base.OnSourceInitialized(sender, e);

        _hwnd = Handle;   // set by the base
        if (_hwnd == IntPtr.Zero) return;
        HwndSource.FromHwnd(_hwnd)?.AddHook(BackdropWindowProc);

        // (The base already hides us from Alt+Tab / the taskbar via WindowHelper.HideWindowFromTasks,
        //  so no manual WS_EX_TOOLWINDOW handling is needed here.)

        // Register our OLE drop target (for start-button drag-to-open) AFTER the AppBar is up, off the
        // source-init critical path, fully guarded and silent. A slow/failed OLE call here (seen over
        // RDP) must never block startup or disturb the AppBar reservation — previously a modal error
        // dialog raised on RegisterDragDrop failure could freeze the bar during init.
        Dispatcher.BeginInvoke(
            System.Windows.Threading.DispatcherPriority.Background,
            new Action(RegisterExternalDropTarget));
    }

    private void RegisterExternalDropTarget()
    {
        if (_hwnd == IntPtr.Zero || _dropRegistered) return;
        try
        {
            NativeDropTarget.OleInitialize(IntPtr.Zero);
            // UIPI bypass — allow drag-drop messages from lower-integrity Explorer.
            NativeDropTarget.AllowDragDropMessages(_hwnd);

            _nativeDropTarget = new PanelDropTarget
            {
                OnDragMove  = OnExternalDragMove,
                OnDragLeave = OnExternalDragLeave,
                OnDrop      = OnExternalDrop,
            };

            NativeDropTarget.RevokeDragDrop(_hwnd);
            _dropRegistered = NativeDropTarget.RegisterDragDrop(_hwnd, _nativeDropTarget) == 0;
        }
        catch
        {
            // Drag-to-open is a nice-to-have; never let its setup take the bar down.
            _dropRegistered = false;
        }
    }

    // Called by the base when the window is actually closing (AllowClose set).
    protected override void CustomClosing()
    {
        StopReservationChecks();
        StopEdgeHover();
        UnregisterNativeDropTarget();
    }

    private void UnregisterNativeDropTarget()
    {
        if (_dropRegistered)
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero) NativeDropTarget.RevokeDragDrop(hwnd);
            _dropRegistered = false;
        }
        _nativeDropTarget = null;
    }

    // ── External drag → start-button hover-to-open ───────────────────────────────
    private StartButtonControl? _hoverStartBtn;
    private System.Windows.Threading.DispatcherTimer? _hoverTimer;

    private void OnExternalDragMove(NativeDropTarget.POINTL pt)
    {
        Point clientPt;
        try   { clientPt = PointFromScreen(new Point(pt.x, pt.y)); }
        catch { return; }

        var hit  = VisualTreeHelper.HitTest(this, clientPt);
        var node = hit?.VisualHit as DependencyObject;
        while (node != null && node is not StartButtonControl)
            node = VisualTreeHelper.GetParent(node);
        var startBtn = node as StartButtonControl;

        if (startBtn != _hoverStartBtn)
        {
            StopHoverTimer();
            _hoverStartBtn = startBtn;
            if (startBtn != null) StartHoverTimer();
        }
    }

    private void OnExternalDragLeave()
    {
        StopHoverTimer();
        _hoverStartBtn = null;
    }

    private void OnExternalDrop(NativeDropTarget.POINTL pt)
    {
        StopHoverTimer();
        _hoverStartBtn = null;
    }

    private void StartHoverTimer()
    {
        _hoverTimer ??= new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(1500),
        };
        _hoverTimer.Tick -= HoverTick;
        _hoverTimer.Tick += HoverTick;
        _hoverTimer.Start();
    }

    private void StopHoverTimer()
    {
        if (_hoverTimer == null) return;
        _hoverTimer.Stop();
        _hoverTimer.Tick -= HoverTick;
    }

    private void HoverTick(object? sender, EventArgs e)
    {
        StopHoverTimer();
        _hoverStartBtn?.OpenMenuForDrag();
    }

    // ── Item content ─────────────────────────────────────────────────────────────
    private bool _growUsed;        // enforce "only one grow-to-fill per panel" across a (possibly staggered) build
    private int  _buildGeneration; // bumped per build so a stale staggered pump abandons itself

    /// <summary>
    /// Builds the bar's item controls. <paramref name="staggered"/> spreads construction across
    /// Background-priority dispatcher passes (used at startup so heavy items don't jam the appbar
    /// reservation handshake); the synchronous path is used for live edits via <see cref="Refresh"/>.
    /// </summary>
    private void BuildItemControls(bool staggered)
    {
        int gen = ++_buildGeneration;
        ItemsHost.Children.Clear();
        _growUsed = false;

        if (!staggered)
        {
            foreach (var item in _def.Items) AddItemControl(item);
            return;
        }

        var queue = new Queue<BarItem>(_def.Items);
        void Pump()
        {
            if (gen != _buildGeneration || queue.Count == 0) return;   // superseded by a newer build, or done
            AddItemControl(queue.Dequeue());
            if (queue.Count > 0)
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, (Action)Pump);
        }
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, (Action)Pump);
    }

    /// <summary>The bar definition this panel renders (so item controls can open their own config).</summary>
    public BarDefinition Definition => _def;

    // Associates a built item control with its model, so a right-click anywhere in the item's area can
    // find which item it is (for the "Configure <type>" command).
    public static readonly DependencyProperty ItemProperty = DependencyProperty.RegisterAttached(
        "Item", typeof(BarItem), typeof(PanelWindow));
    public static void SetItem(DependencyObject e, BarItem v) => e.SetValue(ItemProperty, v);
    public static BarItem? GetItem(DependencyObject e) => e.GetValue(ItemProperty) as BarItem;

    private void AddItemControl(BarItem item)
    {
        FrameworkElement? ctrl = item switch
        {
            LauncherItem    launcher => new LauncherControl(launcher, IsVertical(_panel.Position)),
            TaskButtonsItem tasks    => new TaskButtonsControl(tasks, IsVertical(_panel.Position)),
            SeparatorItem   sep      => new SeparatorControl(sep, IsVertical(_panel.Position)),
            StartButtonItem start    => new StartButtonControl(start, IsVertical(_panel.Position), _def.HeightPx),
            ClockItem       clock    => new ClockControl(clock),
            SystemMonitorItem sysmon => new SystemMonitorControl(sysmon),
            AudioControlItem  audio  => new AudioControlControl(audio),
            SystemTrayItem    tray   => new SystemTrayControl(tray, IsVertical(_panel.Position)),
            PowerItem         power  => new PowerControl(power),
            WeatherItem       weather => new WeatherControl(weather),
            ShowDesktopItem desktop => new ShowDesktopControl(desktop, IsVertical(_panel.Position)),
            MediaItem media => new MediaControl(media, IsVertical(_panel.Position)),
            ClipboardItem clipboard => new ClipboardControl(clipboard, IsVertical(_panel.Position)),
            _                       => null,
        };
        if (ctrl == null) return;

        bool isGrow = item is IGrowToFillItem { GrowToFill: true } &&
            (item is not SeparatorItem { LockPosition: true } || item.HasRestPosition) && !item.HasFixedPosition && !_growUsed;
        if (isGrow) _growUsed = true;

        // The panel fills each item's allotted rect; controls stretch into it.
        ctrl.VerticalAlignment   = VerticalAlignment.Stretch;
        ctrl.HorizontalAlignment = HorizontalAlignment.Stretch;

        BarItemsPanel.SetGrow(ctrl, isGrow);
        BarItemsPanel.SetShrinkable(ctrl, item.Shrinkable);
        BarItemsPanel.SetPositionAnchor(ctrl, item.PositionAnchor);
        BarItemsPanel.SetPositionOffset(ctrl, item.PositionOffset);
        if (!item.HasPositionOverride && item is SeparatorItem separator && separator.LockPosition &&
            double.IsFinite(separator.LockedPositionPx) &&
            separator.LockedPositionPx >= 0)
            BarItemsPanel.SetLockedPosition(ctrl, separator.LockedPositionPx);
        BarItemsPanel.SetDock(ctrl, !item.HasPositionOverride && item is StartButtonItem dockedStart
            ? dockedStart.DockMode : StartButtonDock.Flow);
        SetItem(ctrl, item);   // so a right-click in this area can offer "Configure <type>"
        ItemsHost.Children.Add(ctrl);
    }

    /// <summary>Read a separator's currently arranged slot in local
    /// coordinates, to anchor it before editing rebuilds the controls.</summary>
    // Read-only snapshot: no UpdateLayout, no model writes or panel recreation.
    internal string DescribeLayout()
    {
        var sb = new System.Text.StringBuilder();
        var dpi = VisualTreeHelper.GetDpi(this);
        var configured = ScreenService.ForNumber(_panel.MonitorNumber);
        sb.AppendLine($"panel={_panel.Id}; definition={_def.Id}; name={_def.Name}; monitor={_panel.MonitorNumber}; configuredDevice={configured?.DeviceName}; edge={_panel.Position}; autoHide={_panel.AutoHide}");
        sb.AppendLine($"savedThickness={_def.HeightPx}; registeredThickness={_registeredHeight}; desired={DesiredWidth:F2}x{DesiredHeight:F2}; actualDIP={ActualWidth:F2}x{ActualHeight:F2}; dpi={dpi.DpiScaleX*96:F0}x{dpi.DpiScaleY*96:F0}; itemsHostDIP={ItemsHost.ActualWidth:F2}x{ItemsHost.ActualHeight:F2}");
        try
        {
            var origin = PointToScreen(new Point(0,0));
            var end = PointToScreen(new Point(ActualWidth,ActualHeight));
            sb.AppendLine($"physicalBounds=({origin.X:F0},{origin.Y:F0})-({end.X:F0},{end.Y:F0})");
        }
        catch { sb.AppendLine("physicalBounds unavailable"); }
        foreach (var child in ItemsHost.Children.OfType<FrameworkElement>())
        {
            if (GetItem(child) is not { } item) continue;
            var pos = VisualTreeHelper.GetOffset(child);
            string detail = item is SeparatorItem sep
                ? $"; locked={sep.LockPosition}; savedOffset={sep.LockedPositionPx:F2}; margin={sep.Margin}; grow={sep.GrowToFill}"
                : "";
            sb.AppendLine($"  {item.TypeKey}; positionDIP={pos.X:F2},{pos.Y:F2}; sizeDIP={child.ActualWidth:F2}x{child.ActualHeight:F2}{detail}");
        }
        return sb.ToString();
    }

    public bool TryGetItemPosition(BarItem item, out double start, out double length, out double main)
    {
        start=length=0;
        bool vertical=ItemsHost.ItemOrientation==Orientation.Vertical;
        main=vertical?ItemsHost.ActualHeight:ItemsHost.ActualWidth;
        if (!IsLoaded || !double.IsFinite(main) || main<=0) return false;
        ItemsHost.UpdateLayout();
        foreach (var control in ItemsHost.Children.OfType<FrameworkElement>())
        {
            if (!ReferenceEquals(GetItem(control),item) || !control.IsLoaded) continue;
            var slot=System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(control);
            start=vertical?slot.Y:slot.X;
            length=vertical?slot.Height:slot.Width;
            if (item is SeparatorItem { GrowToFill:true, LockPosition:false } sep && !item.HasPositionOverride)
            {
                double size=2*sep.Margin+(sep.Visible?1:0);
                start+=Math.Max(0,(length-size)/2); length=size;
            }
            return double.IsFinite(start) && double.IsFinite(length) && start>=0 && length>=0;
        }
        return false;
    }

    public bool TryGetSeparatorPosition(SeparatorItem item, out double offset)
    {
        offset = 0;
        ItemsHost.UpdateLayout();
        foreach (UIElement child in ItemsHost.Children)
        {
            if (!ReferenceEquals(GetItem(child), item) ||
                child is not SeparatorControl control || !control.IsLoaded)
                continue;
            var local = VisualTreeHelper.GetOffset(control);
            bool vertical = ItemsHost.ItemOrientation == Orientation.Vertical;
            offset = vertical ? local.Y : local.X;
            // Grow-to-fill separators draw their line in the middle of their
            // slot. Capture the actual visible line when changing to a fixed
            // separator rather than snapping it back to the slot's near edge.
            if (item.GrowToFill)
            {
                double existing = vertical ? control.ActualHeight : control.ActualWidth;
                double fixedSize = 2 * item.Margin + (item.Visible ? 1 : 0);
                offset += Math.Max(0, (existing - fixedSize) / 2);
            }
            offset = Math.Max(0, offset);
            return true;
        }
        return false;
    }

    /// <summary>
    /// Applies edited config. Edge/monitor/height changes are pushed to the AppBar
    /// (which re-reserves and re-places); item-only changes just rebuild controls.
    /// </summary>
    public void Refresh()
    {
        bool edgeOrMonitorChanged =
            _panel.Position      != _registeredPosition ||
            _panel.MonitorNumber != _registeredMonitor;
        bool heightChanged = _def.HeightPx != _registeredHeight;

        if (edgeOrMonitorChanged)
        {
            UnregisterAppBar();
            Screen        = ResolveScreen(_panel);
            AppBarEdge    = ResolveEdge(_panel.Position);
            DesiredHeight = IsVertical(_panel.Position) ? 0 : _def.HeightPx;
            DesiredWidth = IsVertical(_panel.Position) ? _def.HeightPx : 0;
            ItemsHost.ItemOrientation = IsVertical(_panel.Position)
                ? Orientation.Vertical : Orientation.Horizontal;
            RegisterAppBar();
            EnsureReserved();   // confirm the new edge/monitor actually reserved
        }
        else if (heightChanged)
        {
            if (IsVertical(_panel.Position)) DesiredWidth = _def.HeightPx;
            else DesiredHeight = _def.HeightPx;
            UpdatePosition();
            EnsureReserved();
        }

        _registeredPosition = _panel.Position;
        _registeredHeight   = _def.HeightPx;
        _registeredMonitor  = _panel.MonitorNumber;

        // A live edit is a discrete user action on one bar — build synchronously for an immediate result.
        BuildItemControls(staggered: false);
        // Item-only edits must reapply the same saved blur visual state as
        // Appearance sliders, without tearing down the existing capture.
        ApplyBackdrop();
    }

    // ── Context menu / commands ──────────────────────────────────────────────────
    private void Grid_MouseRightButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.Handled) return;
        var item = FindItem(e.OriginalSource as DependencyObject);
        // Separate menu instances prevent app-wide entries or item configuration
        // from leaking between successive clicks on different bar items.
        var menu = BarItemMenu.Create(this, this);
        // The original panel menu used ContextMenu's MousePoint default.
        // Only the panel fallback uses it; dedicated item menus keep their
        // existing anchor. WPF constrains the popup to the clicked monitor.
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        if (item != null)
        {
            menu.Items.Add(BarItemMenu.MakeConfigureItem(this, _def, item));
            menu.Items.Add(BarItemMenu.MakePositionItem(this, _def, item));
        }
        if (BarItemMenu.IncludesAppCommands(item))
        {
            if (menu.Items.Count > 0) menu.Items.Add(BarItemMenu.MakeSeparator(this));
            BarItemMenu.AddBetterBarCommands(this, menu);
        }
        menu.IsOpen = true;
        e.Handled = true;
    }

    // Walks up the visual tree from the clicked element to the item control that carries the BarItem.
    internal static BarItem? FindItem(DependencyObject? node)
    {
        // OriginalSource can be a Run/Hyperlink (a ContentElement), not a
        // Visual. VisualTreeHelper.GetParent throws for those sources.
        for (; node != null; node = GetMenuSourceParent(node))
            if (GetItem(node) is { } item) return item;
        return null;
    }

    private static DependencyObject? GetMenuSourceParent(DependencyObject node)
    {
        if (node is Visual or System.Windows.Media.Media3D.Visual3D)
            return VisualTreeHelper.GetParent(node) ?? LogicalTreeHelper.GetParent(node);
        if (node is FrameworkContentElement content)
            return content.Parent ?? ContentOperations.GetParent(content);
        if (node is ContentElement element)
            return ContentOperations.GetParent(element);
        return null;
    }

}
