# BetterBarLuxe development plan

Base: [Renbo2024/better-bar](https://github.com/Renbo2024/better-bar), commit `154480b0182fe6c9f8445e02fb93a0623ff55fef`.
The original licence and third-party notices remain in the repository.

## Phase 0 — safe development baseline
- [x] Import source from the matching upstream revision.
- [x] Configure the `bblbuild` Windows self-hosted CI workflow.
- [x] Isolate BBL user settings, themes, quick-launch paths and startup entry.
- [x] Allow Windows/Start11 to handle the Windows key (default).
- [x] Confirm build and tests on the actual Windows runner.
- [ ] Confirm Start11 Start-menu invocation and native flyout behaviour on real monitors.

## Phase 1 — Start11 / Windows shell coexistence
- Let the BBL Start button open the Windows/Start11 Start menu without owning it.
- Avoid interfering with native network, audio and notification flyouts.
- Document safe Explorer restart and taskbar restoration procedures.
- Verify running in native-taskbar-coexistence and replacement modes.

## Phase 2 — monitor-specific taskbar profiles
- Use a stable monitor identifier rather than only layout-ordered screen numbers.
- Add per-monitor profile names, duplication, save/apply and fallback rules.
- Prevent profile changes from reordering or losing bars on hot-plug / docking.

## Phase 3 — polish and modularity
- Improve diagnostics/logging for bar, tray and window-monitoring failures.
- Per-panel widget settings and reusable modules.
- Optional visual enhancements after shell functionality is stable.

## Test matrix
Windows 11 single / multi-monitor; Explorer restart; Start11 enabled / disabled;
primary monitor change; monitor disconnect/reconnect; mixed DPI; fullscreen apps;
network/audio flyouts; Windows key and Win+shortcuts; app launch/restart;
app exit restores the native taskbar.

## Important
- BBL starts conservatively: native taskbars remain visible by default.
- When a BBL bar is configured to replace a native taskbar, hide it manually from Advanced.
- The built-in BBL Start button still opens its own menu when clicked; native Start-button delegation is planned separately.
- Updates have been pointed at the BBL repository to prevent accidental adoption of upstream BetterBar releases.

## Phase 1A — four edges and Start11 coexistence (development build)
- [x] Position selector contains Bottom, Top, Left and Right, per monitor placement.
- [x] Vertical AppBar reservation uses width rather than height.
- [x] Vertical stacking for Start, Launcher, Task Buttons, Separator and System Tray.
- [x] BBL flyouts and own Start menu can open alongside vertical bars.
- [x] Start item picker offers **Windows / Start11 Button**.
- [x] Each Start button has modes: Windows-key (default), Ctrl+Esc fallback, BBL built-in menu.
- [x] Remove BBL's low-level Windows-key hook entirely. Windows / Start11 handle physical keys.
- [ ] Verify side taskbars and Start11 on actual multi-monitor Windows 11 desktop.
- [ ] Fine-tune other widgets (weather/graphs/audio) for narrow vertical bars.
- [ ] Investigate Start11's behaviour if neither Windows-key nor Ctrl+Esc delegation triggers its menu.

### Test this development build
1. Close DisplayFusion and old BBL instances; leave Start11 running.
2. BBL Settings → Bars → edit a bar → Placements → choose **Left** on one monitor.
3. Check launcher, task and tray icons stack top-to-bottom. Switch to **Right**.
4. Edit a Start Button → **Start menu** → **Windows / Start11 (Windows key)**.
5. Click it repeatedly; try the **Ctrl + Esc fallback** if needed.
6. Test the physical Windows key (and Win+E/Win+D) with BBL running and exited.
7. Test audio/calendar/weather flyouts at each edge, mixed DPI, and maximized windows.
8. Check native taskbar hiding is *off* in Advanced while diagnosing Start11.

**Known limitation:** A Windows shortcut is a best-effort delegation to the currently
configured Start implementation, not a direct Start11 API call. Start11 may still
open its menu on a different screen or fail due to its own shell integration.
Other complex widgets still need vertical-specific layouts.

## Settings usability pass — 2026-11-23
- Settings pages now constrain the actual inner scroll viewer to the visible client-area height.
- Scroll wheel is explicitly forwarded to the visible page scroller; no more unbounded `Grid *` row.
- Scroll viewer no longer steals keyboard focus from inputs immediately after navigation.
- Advanced and Appearance pages have genuine scrollable containers.
- Theme toolbar wraps on smaller settings windows; editor hint no longer overlaps the theme name field.
- Editing Dark/Light automatically creates a saved editable copy; original built-ins stay intact.
- First changed colour/corner radius remains shown after auto-copy and updates the current palette.
- Bar item drag starts only from the dedicated drag handle, so Edit/Clone/Move/Delete buttons are not accidentally interrupted.

### Desktop acceptance checklist (not covered by unit tests)
1. Resize the Settings window to minimum height, open Bar Editor and scroll from top to last widget.
2. Edit bar name and thickness; switch an existing placement to Left/Right and confirm it sticks.
3. Click every item action (Edit, Clone, Move Up/Down, Delete); use drag handle to reorder.
4. Open the Start, Tray, Launcher, Clock, Weather and Task Buttons pages; scroll to last field and edit it.
5. Open Appearance and select Light, then Dark. Open Theme Editor, edit a built-in swatch and confirm an editable copy is created.
6. Close and reopen settings: the selected custom palette and new bar settings should persist.
7. Verify Ctrl+mouse wheel, PageUp/PageDown, text box typing, ComboBox selection and colour popups still behave.

## BBL native integrations: auto-hide, tray overflow, Windows audio
- Per-placement auto-hide uses ManagedShell's AppBarMode.AutoHide and edge-triggered animation (experimental).
- Each screen/edge placement stores its own AutoHide flag in settings.json.
- Speaker Audio Control can request the native Windows 11 Quick Settings (Win+A) rather than BBL's own audio flyout; microphone still uses the BBL mixer.
- BBL's ManagedShell tray hosts **real application notification icons**, forwarding their mouse events to owner applications.
- Icons are divided into visible/pinned and overflow. The chevron opens the overflow, whose Pin/Hide buttons and drag handles update BBL's persisted tray-pins.json.
- This does NOT transplant Explorer's native notification-area window into BBL; Windows does not expose a supported embedding API. Pinning applies to BBL, not Explorer's Settings.
- Desktop acceptance test required: left/right/top/bottom auto-hide, appbar work-area handling, multimonitor Start11, tray owner clicks, overflow drag/drop, native Win+A, Explorer restart, and system native tray interactions.

## Stability pass — Windows 11 multi-monitor (2026-11-23)
- [x] Auto-hidden AppBars use a transparent WPF top-level window, so the hidden portion is not a black always-on-top rectangle.
- [x] Audio widget has independent horizontal and vertical outer margins.
- [x] Task Buttons have separately configurable horizontal and vertical spacing.
- [x] Monitor-filtered task buttons use the configured placement's monitor instead of the potentially stale panel HWND monitor.
- [x] Reconcile application/window membership every 750ms; skip UI rebuilds if the set is unchanged.
- [x] Retain last-known monitor for minimized windows to keep the task button recoverable.
- [x] Optional hover window previews use DwmRegisterThumbnail, with title/icon fallback for minimized or unsupported windows.
- [x] BBL audio flyout follows the original clicked icon using anchor coordinates, clamps into the same monitor's working area, and repositions when layout changes.
- [x] Repeated click on the same BBL audio button toggles the flyout closed (guard against WPF Deactivated before Click).
- [ ] Manual tests on Windows 11 with Start11, especially layered auto-hide visual correctness and DWM thumbnail rendering for minimized UWP/Win32 apps.
- [ ] Investigate further shell notifications if any application continues to disappear after movement; screenshots and actual bar definitions are needed to isolate missing TaskButtons widgets.

**Windows native Quick Settings limitation:** Win+A is shell-controlled, not per-anchor.
Use Audio Control → disable **Open the Windows audio flyout** to select the BBL-local, button-anchored flyout.

## Visual layout and audio toggle improvements — 2026-11-23

- Task Buttons -> **Task button labels** offers Auto, Icons and text, Icons only and Text only. Auto (the default) removes narrow vertical labels while keeping the task preview/tooltip for the full title. Existing task definitions without the new field deserialize to Auto.
- Start Button -> **Lock Start button position** offers Normal, Left/Top, Centre/Middle, Right/Bottom. These are fixed positions based on the bar's full width/height. They do not depend on the current number of task buttons.
- BarItemsPanel now reserves pinned Start-button areas and gives the other bar items flow zones around the lock(s). A centre lock preserves its viewport-centred position even when a grow-to-fill Task Buttons item changes size. Unlocked definitions retain their previous sequential layout.
- Native Windows 11 Quick Settings uses BBL's own per-source toggle decision: a second press does not dispatch Win+A, avoiding the OS light-dismiss/reopen race. Esc is dispatched only when a recognized Quick Settings shell window is in the foreground.
- BBL-local speaker/microphone flyout retains the separate pre-click WPF toggle path.
- **Known native limitation:** Quick Settings is an operating-system-managed shell surface. If it was closed independently of the BBL button (e.g. Escape, Win+A or click outside), BBL's logical state might be stale, requiring an extra click. No undocumented shell window re-parenting is attempted.

### Manual smoke test
1. Vertical bar -> Task Buttons -> Auto / Icons only: no truncated text or ellipsis, title visible on preview.
2. Toggle text-only and icons-and-text explicitly on a wide horizontal bar.
3. Start Button -> lock to Top, Middle, Bottom; open/close multiple windows and ensure anchored Start does not move.
4. Change task list grow-to-fill and spacers; ensure the Start button keeps its coordinate.
5. Test native Windows audio flyout via speaker button: first click opens, second click closes without reopening. Also switch Audio Control to BBL popup and test the same.
6. Close Quick Settings by clicking outside and reopening via the BBL button; report any stale logical-toggle case to refine shell state observation.

## Compact task buttons and icon-size control (2026-11-23)
- Task Buttons → **Task icon size (px)** is editable independently of button dimensions (4–64, default 16).
- Task Buttons → **Max button width (px)** accepts 10–400 with 1 px increments (was 40–400, step 10).
- Task icon dimensions are capped by the actual button content area so narrow icon-only buttons do not silently grow to 16 px.
- Left/right taskbars now respect Max Button Width for their *square* task buttons. Previously these always occupied up to 52 px regardless of this setting; compact icons can now be centred within the bar thickness.
- Both settings persist in BBL task-item JSON and apply live when saving the Task Buttons editor.
- Manual desktop test: choose Icons only, Max button width 10 and Icon size 6 on a horizontal and vertical bar; confirm compact buttons, icons remain visible, hover previews still work and button click restores the correct window.

## Windows-like icon-grid tray — 2026-11-23
- The chevron now shows **two small 7-column icon grids** instead of text rows: **Pinned to taskbar** and **Hidden icons**.
- Drag the icon itself from either grid into the other (no Pin/Hide buttons, no separate handles). Both sections remain drop targets even when empty.
- A drag starts only after Windows' minimum drag distance, preserving ordinary tray-app clicks. Left-click activation is forwarded to the icon owner on mouse-up if no drag started; right-click menus continue to use ManagedShell callbacks.
- The overflow popup temporarily sets `StaysOpen=true` during `DoDragDrop`, avoiding the loss-of-mouse-capture dismissal that broke the old drag handles. Once the operation ends, normal outside-click light-dismiss is restored.
- Bar-pinned icons are draggable too: dragging directly from the bar opens the two-grid flyout so icons can be moved into Hidden.
- The pinned icon strip on the taskbar is now compact: default native icon draw size 16px, cell capped by icon size + spacing + 4px instead of filling the entire bar thickness. Setting: System Tray → **Tray icon size on taskbar**, 8–32px.
- Overflow icon tiles use 18px native icons in 32px cells with hover tips (titles) and no visible text labels.
- Pin/unpin still updates BBL's `tray-pins.json` on its tray STA, independent of Explorer's own notification-area preferences.

### Required desktop test
1. Open tray overflow, drag a pinned tile into the Hidden icons grid; the icon disappears from BBL's bar and appears under Hidden.
2. Drag that same tile back into Pinned; confirm it reappears on BBL and remains pinned after BBL restart.
3. Unpin everything and drag into the empty pinned grid (drop zone must remain usable).
4. Drag from the BBL bar directly onto Hidden, with overflow opening automatically.
5. Check ordinary left/right clicks on a tray icon still invoke its owning application and do NOT unintentionally drag it.
6. Check tray popup can be dismissed by outside click or Close, and works on all four edges.
7. Check multi-monitor layouts and different DPI scales; ensure appbar auto-hide stays visible while the tray popup is open.

## Appearance, colour propagation, and BBL branding (2026-11-23)
- Appearance adds **Taskbar background opacity** (0–100%, default 100) and **Blur behind taskbar** (default off); both persist in app.json.
- Opacity multiplies the alpha channel in the theme editor's existing Panel background colour picker. Native Windows Acrylic is requested for normal bars when enabled; auto-hide always uses WPF layered transparency instead (native acrylic cannot be relied on with layered windows). A failed native blur falls back to a solid themed background, not a black/blank rectangle.
- PanelManager re-creates an AppBar window only when its layered/non-layered rendering mode changes. Updating colours within the same mode updates the brush/native backdrop without touching the registered shell AppBar.
- ThemeService emits PaletteChanged after theme selection and live edits. Task-button active/unselected underline brushes and audio level meter colour re-evaluate theme Accent or TaskBtnUnselectedAccent immediately. Explicit per-widget underline/meter colour overrides remain respected.
- Tray popup close control shrunk from 22px to 14px, transparent with theme text. Pinned/Hidden tray drop zones use TaskBtnHoverBg and PanelSeparator rather than white hard-coded fills; drag highlighting uses the current theme Accent.
- Visible product labels (Settings title, wizard, start-menu messages, context menus, import/export and help README) now use BBL. Internal BetterBarApp namespaces, BetterBarLuxe application data, existing config format identifiers and historical GPL attribution remain unchanged.
- Manual desktop QA: toggle opacity through 0/50/100, switch blur on/off, check all four edges including auto-hide and monitor DPI differences; switch between built-in light/dark/custom themes, verify task underline, audio meter and tray backgrounds update LIVE; test in Start11 mode.

## Global icon tint — 2026-11-23
- Appearance -> **Automatic taskbar icon tint** is off by default. Enable, choose a tint colour, adjust Tint intensity 0–100%, and choose **Colour tint** (retains per-pixel brightness/shading) or **Monochrome** (flat colour).
- Applies without touching source files or Windows icon registrations: task-button icons, launcher icons, both pinned/hidden system tray grids, and BBL's Start, audio, power and launcher Add vector glyphs. It does not recolour text labels, task-status underline pills, or the audio meter.
- WPF Image controls retain their original ImageSource using a private attached property. Live preference changes invalidate the weak-source image cache and refresh only icon visuals; no taskbar/appbar rebuild, window toggle or tray host reset is required.
- AppPrefs persists `IconTintEnabled`, `IconTintColour`, `IconTintStrength` and `IconTintMode` in `%APPDATA%\\BetterBarLuxe\\app.json`. Legacy installs default to OFF.
- Tint algorithm uses straight-alpha BGRA32, preserves alpha (including antialiased edges), and works with BitmapSource and DrawingImage. All created sources are frozen, and failures fall back to original app images.
- Vector glyphs use a dynamic `BBLIconForeground` brush that follows the same colour and the currently selected TaskBtnFg theme when the global tint is off. Existing theme changes update this resource.
- **Manual checks**: toggle on/off; use bright red, green and white colours; compare Tint vs Monochrome; drag to/from tray overflow; open and minimize tasks; hover previews should retain original window graphics; try mixed-DPI dual-monitor setup; verify no noticeable lag or icon flashing on colour changes.

## Launcher source folder and replacement native blur (2026-11-23)
- Launcher and Start Button Quick Launch editors use responsive 2-column Grid: a freely editable folder path plus an always-visible Browse button. Press Enter or move focus to validate/commit; Browse uses OpenFolderDialog with the current directory preselected. Invalid/inaccessible locations are rejected with a clear warning; blank path restores the automatically managed per-widget folder.
- Folder edits persist immediately. Launcher IconOrder is reset to avoid mixing shortcuts from different directories. Each primary/secondary launcher remains independently configurable by its model's stable Id.
- Native blur rework: no longer use `DWMWA_SYSTEMBACKDROP_TYPE` and `DwmExtendFrameIntoClientArea` directly on the WPF AppBar; this was reported to produce black/solid taskbars. The WPF bar now stays layered/transparent. A separate Win32 `PanelBlurUnderlay` HWND is inserted directly BELOW it in Z-order, rendered through the simple `ACCENT_ENABLE_BLURBEHIND` composition state (with Acrylic fallback). The native underlay is no-activate/click-through/no taskbar entry, is not an AppBar and is cleaned up when BBL closes. It tracks AppBar window geometry in physical screen pixels for multiple monitors/DPI.
- Appearance -> Blur behind taskbar includes a **Blur visibility (%)** slider, 0–100 (default 75). Native blur radius is controlled by Windows and cannot be adjusted with this API. Slider changes alpha of the colour overlay atop the blur, from ~85% theme tint to ~8%, i.e. stronger visible blur at higher settings. Settings persist in app.json as `TaskbarBlurVisibility` without changing old configs.
- Auto-hide bars still use ordinary transparency; native blur is only attempted for non-autohide bars. Failure to create the native Win32 underlay falls back to WPF translucency (rather than opaque/black).
- Manual acceptance: check blur on/off at 0, 50, 100 and taskbar opacity 100/50; verify bars across monitors/edges, Z-order when full-screen apps run, auto-hide disabled blur behavior, mouse clicks/drop targets, correct bar reservation and no black rectangle; test Launcher and Start Quick Launch paths with browse, typed, invalid, and blank reset.

## Smart icon tint and hover-stable tray fixes — 2026-11-23
- Appearance > Automatic taskbar icon tint > Rendering style adds **Smart tint (preserve white highlights)** alongside Tint and Monochrome. Existing numeric mode values (0/1) are unchanged; Smart is mode 2, persisted by AppPrefs.
- Smart mode recognises bright, low-saturation RGB pixels (white, near-white and soft grey highlights) with a smooth opacity weight and leaves genuine white pixels unchanged. Saturated pastels and dark pixels are recoloured; per-pixel alpha stays exact. The BBL vector glyph resource follows the same white-preservation rule.
- TaskButtonsControl retains the last non-null app ImageSource across transient ManagedShell Icon=null updates. A neutral window glyph appears if an app supplies no initial icon; the existing 750ms monitor check retries only missing icons until the shell provides one, avoiding repeated repaint of valid icons.
- TrayHostService caches frozen bitmap snapshots by live NotifyIcon identity so unrelated hover/title notifications no longer clone every icon source.
- SystemTrayControl compares icon identity/order and cell geometry. If unchanged it **reuses pinned icon Buttons, the chevron and overflow icon Buttons**, refreshing only a changed tooltip/image in place. It no longer clears Canvas/UniformGrid and causes MouseLeave/MouseEnter loops on each 500ms tray snapshot. Structural changes still update the entire layout, so pin/unpin drag behaviour continues.
- Additional test coverage for Smart white preservation, alpha/strength, and tray visual-tree reuse versus owner replacement/order changes.
- Manual verification: hover pinned icons and chevron for several seconds without flashing; check task icons when opening/closing apps and switching displays; enable Smart tint for a coloured app with a white logo/background; check drag pin/hidden and 0–100% tint strength.

## Real desktop-sampled blur replacing black/solid native Acrylic — 2026-11-23
- The previous DWM-accent/secondary-native-HWND implementation is **not used**. On newer Windows it could return API success without painting any blur, and users observed black/opaque fills. PanelWindow instead samples the screen behind its existing transparent WPF AppBar using `PanelBackdropCapture`, displays a frozen in-memory BitmapSource underneath the taskbar controls, and uses WPF `BlurEffect` on *those captured pixels*.
- `Appearance > Blur behind taskbar > Blur strength` (0–100) now changes real Gaussian blur **radius** 0–30 DIP. The panel opacity setting controls the tint over captured pixels; no opaque native underlay exists.
- Preferred live mode (approx. 3 captures/second): use Windows 10 2004+ `WDA_EXCLUDEFROMCAPTURE` on BBL's own AppBar HWND so BitBlt screen sampling excludes BBL and includes what is *underneath* it. On WPF layered windows where that call fails, take a **single** static capture after briefly setting the window's `Opacity=0`; do not repeatedly hide the bar, which would cause flicker. If capture fails or is uniformly near-black, retain normal WPF transparency — never draw an invalid black frame.
- The capture is screen-local (negative-coordinate monitors supported), limited to 3,000,000 physical pixels, includes 40px blur padding where available, is performed in memory only, and discards the GDI bitmap immediately. Nothing is written to disk or sent anywhere. Display affinity is restored when the feature is disabled/closing.
- Auto-hide bars remain transparency-only. The settings page has a live status text: Live desktop blur, Static desktop blur (capture unsupported), or capture unavailable fallback.
- **Manual verification required:** confirm blur appearance on this user's Windows version; check status text and drag windows behind the bar to see if the blur updates, test primary/secondary monitors, corners, auto-hide on/off, colour/opacity changes and screen recording (a capture-excluded BBL bar may not appear in a screen recording while live blur is enabled). Runtime Windows composition cannot be validated solely by compiling/tests.

## Vertical / auto-hidden backdrop support — 2026-11-23
- The desktop screenshot + WPF Gaussian renderer is verified working on the user's horizontal (screen 1) bar. Previous `WantsBlur(autoHide)` explicitly excluded any auto-hidden bar, so a vertical primary-monitor placement configured with auto-hide was never eligible. The new screenshot renderer does not need that restriction; blur now applies regardless of auto-hide and is part of the translated `OuterGrid` like other bar visuals.
- The captured padded bitmap now resides in a dedicated hit-test-transparent `Canvas` spanning the bar viewport. It is positioned in DIPs via `Canvas.SetLeft/Top`, preventing a large tall bitmap and negative padded margins from affecting narrow vertical `Grid` measurement/clipping. Existing bitmap capture, DPI conversion, fallbacks, and horizontal layout are unchanged.
- Regression tests cover enabled/disabled blur with and without auto-hide. **Manual QA**: blur on Left and Right sides, primary display and screen 1, auto-hide reveal/hide, screenshot fallback status, different per-monitor scaling, popup/drop target hover, fullscreen placement. Never assume automated tests prove the image is actually blurred on the user's desktop.

## Blur tint / Appearance viewport / separator position locks — 2026-11-23
- Fix **blur looks clear instead of accent-coloured**: the previous tint was assigned to `OuterGrid.Background`, which is underneath the opaque captured screenshot. A new hit-test-transparent `BlurColourOverlay` Border is explicitly placed AFTER the captured/blurred bitmap Canvas and BEFORE `ItemsHost`. It uses the selected theme's `Accent` RGB and is refreshed with live palette edits; the taskbar's actual icons remain on top.
- Clarify slider input/output: **Blur amount** = 0–100% maps monotonically to real Gaussian 0–30 DIP radius and displays percentage plus radius; **Accent colour tint** = independently selectable 0–100% theme Accent overlay alpha, multiplied by user background opacity. Default accent tint is 60% (old configs automatically receive this default), saved as `TaskbarBlurTint` in app.json. Changing either slider updates the live bar without recreating the HWND, without replacing the bitmap capture timer, and without changing icon tint preferences.
- Fix **Appearance only appears maximized** from both sides: Appearance now uses the same bounded, grid-star-row ScrollViewer arrangement as other settings pages; its NavigationView entry moved from FooterMenuItems to main MenuItems, keeping it visible at normal settings-window heights.
- **Individual separator position lock**: each SeparatorItem persists `LockPosition` and `LockedPositionPx`. Its settings page has a toggle and a recapture button. Enabling reads the actual arranged coordinate of that separator on an active bar (primary preferred when definition spans monitors), measured from left on horizontal and top on vertical. Growing separators capture the position of their visible dividing line. Grow-to-fill is disabled while locked. Unlock returns the separator to ordinary flow.
- BarItemsPanel anchors fixed separator slots at the recorded offset and divides the normal item flow into independent constrained zones, avoiding drift as tasks grow/close. Existing normal-flow solver is unchanged whenever no locks exist. Docked Start buttons use their existing fixed viewport positions as additional anchors. If insufficient room, adjacent flow items shrink/clip to avoid displacing the fixed separator. Saved positions are clamped to available bar length when resolution changes.
- Automated tests verify blur tint alpha/clamping independently from blur radius and separator stability for horizontal, vertical, multiple locks and centre-docked Start. **Manual acceptance**: Appearance visible in default-sized and minimum-sized window; changing theme Accent recolours blur; strength and colour sliders behave independently; test pinning a separator before a dynamic Task Buttons item and after it, task-count changes, restart persistence and vertical bar.

## Hi-resolution task-button icons (2026-11-23)
- Root cause: `TaskbarService` previously requested `ManagedShell.Common.Enums.IconSize.Small` (commonly 16 physical pixels), and `TaskButtonsControl` displayed that small WPF bitmap directly, enlarging it for configured icon sizes. Launcher instead uses `ShellIconService.GetIcon` with an explicit DPI-adjusted size through the shared STA `IconLoader`, explaining why launchers were sharper.
- Changed the shared `TasksService` request to `IconSize.Large` (native large window artwork, commonly 32px) for an immediate improvement even where the executable cannot be resolved.
- `TaskIconService` resolves the real executable via `GetWindowThreadProcessId` and `QueryFullProcessImageName` with `PROCESS_QUERY_LIMITED_INFORMATION`. For regular Win32 apps whose current bitmap lacks adequate pixels, queue a 64–128 physical px Shell icon through the **existing single STA Shell worker**. High-quality WPF interpolation and the existing original-image tint pipeline preserve sharp edges and Smart tint.
- Never block or reconstruct task buttons while loading. Initial native/per-window icons appear immediately, and the asynchronous higher-resolution result replaces them only if the same window/button still exists and its latest native bitmap is lower resolution. Keep the high-res artwork when subsequent ManagedShell icon-change events report a lower-quality 16/32px image; preserve high-resolution native updates when available.
- Avoid replacing specific UWP window/PWA icons with generic ApplicationFrameHost/RuntimeBroker or browser process artwork. Protected/elevated processes and failed shell extraction retain ManagedShell's icon, never blank the button.
- Automated tests cover pixel-size choice across DPI, upgrade thresholds, and browser/system-host exclusions. Desktop QA: compare task buttons with adjacent Launcher icons at sizes 16/24/32/48/64 on both monitors, with/without Smart tint, open and close task windows, and observe whether PWA/UWP icons keep their identity.

## Persistent desktop blur recovery + atomic preferences (2026-11-23)
- Problem reported after the capture-based renderer began working: the visual blur vanished after uptime, settings changes or BBL restarts despite the option remaining enabled. Root cause in the prior source: after four invalid live frames `PanelWindow` stopped the **only** capture timer, restored display affinity, took a **one-time** static snapshot and stayed forever in that failed/static mode. If the snapshot failed, `_staticCaptureAttempted` prevented any future retry. `ApplyBackdrop` returned immediately when `_blurSessionRunning=true`, so adjusting sliders/theme did not restart stalled capture. This is a runtime capture-state bug, not simply a missing saved bool.
- The new `BlurCaptureRecoveryPolicy` retries failing native exclusion after 2/4/8/16/30 seconds (30s cap). The capture timer **always remains running** when blur is enabled. Live frame failures retain the last valid screenshot, without showing new black/blank frames; four consecutive failures move to recovery, then fresh exclusion is periodically reattempted. Success resets the retry count. Changes to Appearance properties reuse the same capture session and do not drop the last image. Closing/disabling blur stops the timer, resets exclusion, and releases the image.
- Where Windows refuses live capture, BBL takes a one-time unobstructed static snapshot and keeps it visible while trying to activate live capture in the background. If no good snapshot exists, static fallback retries no more often than once every 30 seconds to avoid continual taskbar flashing.
- `AppPrefs.Save` now writes complete JSON to a sibling `app.json.tmp` before atomically replacing `app.json` using `File.Move(overwrite:true)`. This avoids truncated preferences when a process is closed while dragging Appearance sliders. Blur-enabled, radius, accent tint, and opacity values already round-trip and are not reset by the new recovery lifecycle.
- Unit coverage validates the failure threshold, retry schedule, reset on successful capture, and fresh-session recovery. Real-world acceptance required: leave blur enabled through several wallpaper/window changes, monitor sleep and wake, navigate Appearance, drag blur sliders, then restart BBL. In Appearance, check the status text for live/static/retrying mode if it stops responding.

## Smooth auto-hide blur with desktop-anchored screenshot (2026-11-24)
- ManagedShell `AppBarWindow` does NOT move the native HWND during auto-hide: it animates `AutoHideElement.RenderTransform.X/Y` with `DoubleAnimation` (150ms show, 300ms hide). BBL's `AutoHideElement=OuterGrid`, which also contains the captured blurred bitmap. The bitmap therefore appeared to slide with the bar between the existing 350ms screen captures.
- `PanelWindow` now counter-translates **only the inner `BlurBackdropImage`** by negative `OuterGrid.RenderTransform` during WPF animation frames. The moving `Canvas` clip remains part of the bar, preserving the reveal/hide viewport, but the blurred pixels stay anchored to the desktop's physical position. Because the cached screenshot is physically stabilized, motion looks smooth without requiring 60 captures per second.
- Subscribe to `CompositionTarget.Rendering` only between inherited `OnAutoHideAnimationBegin/Complete` notifications, with a 1.2s safety limit in case an animation is interrupted. At rest/hidden no 60fps event runs; the last counter-translation is applied once at animation completion.
- `AutoHideBlurMotion` uses **350ms (~3fps)** normal capture and **67ms (~15fps)** capture only during a reveal/hide animation, if enabled. Timers still use `DispatcherPriority.Background`; they naturally coalesce under UI load, with no parallel screen grabs. Existing black-frame detection, last good frame retention, Windows display-affinity recovery and accent tint are not modified.
- Appearance now has **Smooth auto-hide blur** (enabled by default, persisted as `TaskbarSmoothAutoHideBlur`). Disabling returns to old 350ms capture rate and stops counter-translation. It does not switch off normal blur or affect non-auto-hidden bars.
- Unit tests cover capture cadence combinations, x/y counter-translation for either dock orientation, invalid transform values and the bounded 15fps motion burst.
- Desktop verification required: enable auto-hide and blur on both vertical primary and horizontal secondary taskbars; compare transition while slider enabled/disabled, normal and reversed animations, idle CPU and GPU, opening windows beneath taskbar, Settings edits, monitor/DPI transitions, sleep/restart. Automated tests do not measure actual screen-refresh cost or visual alignment.


## Start11 native composition experiment — 2026-11-26
- The existing Advanced → Start11 compatibility patch preference now enables a native 1×1 physical-pixel layered window per monitor, with constant alpha 1/255, click-through, topmost, tool-window and no-activate styles. No WPF surface, input hook, periodic redraw or registry modification.
- The monitor identification labels are Settings-only again; closing Settings destroys their full-monitor WPF windows. Minimized Settings retains its normal labels.
- The native windows follow display topology changes, are destroyed on disable/exit, and retain unchanged monitor positions. Startup retains the existing 750 ms delay.
- Hypothesis only: a nonzero-alpha surface may influence DWM composition; a 1×1 window is not guaranteed to force any particular presentation path. Start11 behaviour and graphics overhead require native acceptance.
- Test: close Settings, enable patch, repeatedly open Start11 with Win on each monitor and after app switches; verify menu visibility and typing. Compare disabled state with Settings closed. Test restart, display disconnect/reconnect, no focus theft, mouse clicks at overlay corner, GPU memory and fullscreen presentation. If ineffective or performance regresses, turn the patch off; do not modify taskbar hiding or Start11 registry as part of this test.


## Start11 menu positioning experiment — 2026-11-26
The existing toggle now starts the pixel fallback until the owner explicitly captures and confirms the actual Start11 menu identity. Advanced → Capture (5 seconds), open Start11 with Win, leave it open, then dismiss and confirm. Unknown or generic shell window classes and unrelated executables are rejected; diagnostic metadata (no window titles, keystrokes or screenshots) can be copied from Advanced. Only the exact confirmed executable path and class are persisted; HWND/PID are never persisted. Reset forgets the identity and restores the pixel fallback. After confirmation the native pixel overlay is disabled to isolate the positioning experiment. The foreground WinEvent hook observes activation without intercepting keys; moves only a matching foreground root popup, does not activate, resize, show, change Z-order, or alter Explorer/taskbar settings. Position is based on the clicked BBL Start button (short-lived hint) or a native Start button on the menu's actual monitor. One delayed attempt and an asynchronous repaint request per foreground transition; no polling or repeated fights with Start11. Cross-monitor DPI, hidden auto-hide anchors, popup identity and native visibility must be tested on the owner desktop. Reset/disable if it misbehaves. Stardock's private menu class is not documented; no successful detection or visibility fix is claimed before owner testing.

### Owner capture — DV2ControlHost (2026-11-26)
Both owner captures identified the Explorer-hosted `DV2ControlHost` root popup, style `0x94000001`, extended style `0x00080088`, visible and uncloaked. This class is now accepted only with the genuine Windows Explorer image, current shell process ownership, visible popup and layered/topmost/tool-window style bits. Capture and explicit confirmation are still required. Added exact captured rectangle/style regression cases and negative checks. Native positioning and repaint remain unverified. The diagnostic log now records shell ownership.

### Keyboard openings and placement latency
Owner reports both BBL Ctrl+Esc buttons now work reliably and reposition, while physical Ctrl+Esc and Win remain inconsistent. Calibrated integration now observes top-level SHOW/HIDE as well as FOREGROUND events; a hide or foreground departure cancels pending work. A show-only opening can be processed if the exact confirmed visible popup remains present and the original foreground has not changed. For keyboard openings, prefer the last active application's monitor, then actual menu monitor, then pointer monitor if an eligible BBL anchor exists; explicit clicked buttons still take precedence. Initial attempt at 35ms and one settling attempt 120ms later; one diagnostic verification 200ms later, no continuous polling or keyboard hook. Retains strict window identity validation before each move, no Z-order/activation/resize changes. Logs opening source, monitor choice, early/settle and final geometry. Test both buttons, keyboard Win and Ctrl+Esc, switching monitors, repeat open/close and restart. Calibration persists unchanged. Visual flicker and visibility still require desktop validation.

### Physical Start intent and Win shortcuts
Owner reports both mouse Start buttons now work very well; physical Win/Ctrl+Esc remain unreliable, and releasing Win after Win+R may expose the Start11 popup. Keep develop as the working branch and main owner-promoted; no experiment branch required. The old intercepting WinKeyHook remains uninstalled. The calibrated toggle now installs a passive low-level gesture observer that forwards every key unmodified and ignores injected input; no ordinary key logging or persistent key history. Solo Win release and Ctrl+Esc authorize a bounded foreground recovery probe (up to six 50ms checks); Win combinations cancel pending positioning/repaint and briefly suppress unsolicited menu events. A nonforeground show without explicit intent is ignored. Button anchor path is unchanged. The observer is removed on toggle off/exit. This addresses BBL surfacing a popup during a shortcut; it cannot guarantee that Start11 itself will not independently open a menu. Test both buttons, solo left/right Win, Ctrl+Esc, Win+R/E/D/L, repeated chords, settings closed and after restart. No shortcut remapping or targeted window closing.

### Native Quick Settings positioning (2026-11-26)
Independent calibration in Advanced: Capture, Win+A once, leave the actual native audio/network panel open for 5 seconds, dismiss and confirm. Persists exact class and executable in app.json, not HWND/PID; reset disables positioning without affecting Start11. Accepts known ShellHost/ControlCenterWindow and legacy ShellExperienceHost/CoreWindow pairs from Windows System32/SystemApps, then revalidates foreground root, visible/uncloaked state, identity and PID before moving. BBL speaker-button native mode alone starts a short 35ms foreground probe (700ms deadline), followed by at most one settling correction after 120ms. Centre along the button, adjacent to the bar, clamped to monitor working area. No keyboard hooks, overlays, resize, Z-order changes or synthetic input beyond existing Win+A. Built-in audio/microphone flyouts and manual Win+A untouched. Test all orientations, both monitors, open/dismiss cycles, and Wi-Fi/Bluetooth subpages. Copy diagnostics if unsupported identity, window doesn't move or snaps back. Native shell can override placement; success needs desktop test.

### Quick Settings secondary-monitor follow-up
Owner reports primary calibration and positioning work; secondary speaker button does not show flyout. Don't assume calibration is monitor-specific. Allow transient foreground transitions during the explicit speaker-opening probe (up to 1s), but still move only a confirmed foreground root window with exact class/path/PID. Reset logical button-open state if no flyout appears or matched flyout loses focus during settling, so failed requests do not consume the next click. Log requested monitor, button/bar/work geometry, intermediate foreground class, source monitor, timeout and delayed post-move rectangle. This is a targeted probe/toggle fix, not proof that cross-monitor XAML rendering works. Existing Start11 behavior left unchanged pending successful/failed keyboard traces.

### Owner diagnostics: keyboard anchor and oversized native flyout
Captured keyboard WinTap correctly matched DV2ControlHost but logged no usable BBL Start button, leaving initial (0,2256) geometry offscreen for this monitor arrangement. Mouse click moved to (80,1040) successfully. Keyboard fallback now queries live PanelManager windows and native Start controls, reconstructs hidden bar geometry using configured monitor/edge if needed, and falls back to a matching prior clicked anchor or measured relative button position. If no preferred device matches, choose first live usable anchor. Click route remains unchanged. Quick Settings capture (768x2064) moved to the secondary (1920x1024 working area) without resizing; it was still 2064 high after the move. For confirmed foreground Quick Settings only, compute a one-time DPI-adjusted size bounded by target working area, request size/position together, and retain that request on the bounded settling pass. Log both DPIs, requested size and final observed size. This is experimental: XAML may ignore/override resizing or retain internal layout; inspect desktop and diagnostics. Test primary and secondary clicks, keyboard Start on both monitors and Win shortcuts. No calibration reset required.

### Preserve working Start11; Quick Settings return-to-primary and layout investigation
Owner confirms Win, Ctrl+Esc and both BBL Start buttons work on 27c3df7. Do not modify Start11 behavior. Secondary Quick Settings now works, but primary clips after host resizing. Store native-sized per-device observations in memory and never learn BBL's own resized dimensions as native. For the calibrated modern ControlCenterWindow host, restore a known primary native size or expand a compacted host to primary work-area height when no native reference exists. Preserve the existing smaller-monitor sizing; legacy host unaffected. This is a targeted experimental host-size adjustment, not confirmation that internal XAML content reflows. Owner also reports thicker secondary bar and changed primary item positions; the preceding commit did not edit any sizing/arrangement/persistence code, so root cause is not established. Advanced → Copy layout diagnostics is read-only: reports monitor bounds/work area, saved vs actual panel sizes, DPI and item/locked separator offsets. Do not change layout models or reset user settings. Compare against a known-good build using a backup of settings.json if required.

### Optional move-to-next-monitor caption button
Owner requested a minimal BBL-accent square with a monitor/arrow glyph, no custom-titlebar support or complex snapping. Advanced toggle defaults off and persists. A single nonactivating native companion is shown only for the foreground eligible standard-caption window with reported DWM caption bounds and at least two monitors. WinEvent foreground/object updates coalesce into a one-shot refresh; no idle polling, keyboard hooks, injection or foreign window subclassing. Theme changes repaint the glyph. Click revalidates foreground HWND/PID and cycles primary-first then top/left monitor order. Restored windows use proportional working-area position and size, clamped to destination; maximised windows use a bounded async restore/move/remaximise sequence. True borderless fullscreen, owned/tool windows and BBL itself are excluded. Custom titlebars and elevated/protected applications may not work; OS/app min-size constraints may override geometry. Test Explorer/Notepad on mixed DPI, repeated transfers, max/restore, task switch, Start11/audio coexistence, toggling, monitor detach and idle footprint. No changes to the established Start11, Quick Settings or bar layout services. Desktop behavior not verified by policy tests.

### Caption companion follow-up
Owner reports button only on windowed Xenon primary. Use visible DWM frame and clipped caption row, shrink button to fit maximised caption, fallback to visible GetTitleBarInfo standard caption with conservative button reservation. Track foreground even when no button is currently shown, observe own foreground changes to hide companion, retry geometry twice after a coalesced event. No steady-state polling. Copy diagnostics reports geometry and eligibility without titles. BBL Settings still excluded intentionally; true fullscreen without caption remains unsupported. Start11, Quick Settings and taskbar layout unchanged. Desktop test required.

### Caption move click follow-up
Owner reports button appears most of the time but does not move windows. Do not change placement policy. Pin the validated target HWND/PID on button down, capture mouse until release inside the button, defer move outside mouse message, suppress redundant same-target foreground hide and pause geometry refresh during press. Revalidate original foreground/live PID without repeating unstable caption geometry. Record down/up, rejected clicks, requested rectangle, Win32 success/error, destination confirmation and maximise/timeout phases. No input injection. Requires desktop testing; elevated apps may deny relocation. Existing integrations unchanged.

### Caption button appearance
Owner confirms click/move works on c503578. Keep click, move and geometry unchanged. Change only native companion rendering to per-pixel-alpha layered surface (one-alpha hit surface rather than fully click-through alpha zero), preserving original glyph shape and size. Default muted mauve #B09AAF on transparent background. Appearance card visible when feature enabled; icon picker, alpha-capable background picker, preview and reset, persisted separately in app.json. Repaint on size or settings changes only; no continuous painting. GDI handles released in finally. Test click on blank transparent portions as well as glyph, both monitors, maximised/windowed, appearance persistence and toggle. No changes to Start11, Quick Settings or layouts.

### Exposed titlebar companions on multiple windows
Owner confirms transparent glyph works; requests visible inactive windows too and a slightly higher glyph. Keep caption bounds and move scaling unchanged. Enumerate desktop Z-order after coalesced WinEvents, track one small layered companion per eligible exposed caption, discard those occluded/minimised/destroyed, insert companion directly above its own target in the correct topmost/normal band. Click pins exact target HWND/PID regardless of foreground; move validates same live window. No steady-state polling. Shift glyph up 12% of button height (~3 DIPs) without altering hit rectangle. BBL windows, nonstandard/titleless and protected windows remain excluded. More native handles than single-companion version; measure idle resource cost. Test overlapping windows, side-by-side monitors, inactive click, max/restore, rapid focus changes, Start11 and audio coexistence. Desktop verification pending.

### Multi-window visibility follow-up
Owner reports inconsistent inactive visibility across monitors. Removed rectangular occlusion filter: visible window rectangles include transparent shell surfaces and are not reliable opaque regions. Walk actual desktop Z order (GetTopWindow/GW_HWNDNEXT), skip companions, insert each directly above its target in same Z band, rely on native composition for real occlusion, check actual band rather than cached request. Retain small companions even when covered; remove on minimize/hide/destroy/ineligible, no polling. Cache previously validated caption only for same live HWND/PID, styles, DPI, frame dimensions and max state when inactive caption query fails. Clear cache on lifecycle/display changes. Diagnostics record retained captions, lost caption and stacking errors. Removed tests for discarded rectangular filter. Desktop verification required; native stacking and click behavior must be tested. No change to appearance or move policy.

### Settings and Screen Manager
Appearance and Advanced long cards use full-width stacked controls rather than narrow side-by-side content. Screen Manager adds editable logical slot names and physical device assignments, validated before apply. AppPrefs persists explicit mappings; disconnected assigned devices reserve their slot, new devices fill unused slots. Original default numbering remains when no overrides exist. Per-bar monitor numbers unchanged; only affected enabled AppBars are recreated together on an explicit remap. Windows primary unchanged. Device names are Windows display identifiers, not hardware serials; driver changes may require reassignment. Existing identify overlay displays custom labels. Test at minimum settings size, scroll and blur controls, rename, swap, reset, restart, disconnect/reconnect, Start11 and native flyouts; no live verification yet.

### Calibration and display-name polish
Screen Manager reads active Windows display paths using QueryDisplayConfig and DisplayConfigGetDeviceInfo to show monitor friendly names and original DISPLAY identifier, with hardware-ID/GDI fallback. Read only; saved device mappings unchanged. Calibration cards use numbered steps; three non-layout diagnostics buttons use compact accent-text styling. Layout diagnostics remains unchanged.

### Release preparation
Added main-only GitHub-hosted packaging/release pipeline with pinned Velopack 1.2.0, automatic 0.9.run-number version, full package and licence inclusion. Develop can smoke-package without publishing; existing private Downloads build remains guarded. Updater distinguishes inaccessible release/errors, serializes requests, supports pending restart, and uses graceful shutdown. See RELEASING.md for mandatory runner removal, privacy/licensing audit and end-to-end install/update tests before public launch. No repository visibility or main changes in this commit.

### Appearance backdrop mode
Theme editor is immediately below theme selector. Always-visible Transparency/Blur master switch selects solid, transparency or blur; inactive card is collapsed. Blur uses effective 100% opacity without overwriting the saved transparency slider; switching off master clears blur mode, re-enabling opens transparency. Existing saved active effects migrate via nullable master preference. Test toggles, persistence, theme changes and auto-hide.

### Win shortcut focus guard
The passive keyboard observer blocks Start11 positioning/repaint for the entire physical Windows-key hold and 1200 ms after a chord. A show event during a possible solo tap is deferred until actual WinTap; chords discard it. The synchronous hook state closes the queued dispatcher cancellation race. Existing Start11 diagnostics include a bounded 1.5-second shortcut foreground trace (HWND/class/PID only). No focus restoration, synthetic input, window closing or new keyboard interception. Desktop Win+R, solo Win, Ctrl+Esc, click Start and Win+E/A testing required.

### Win+R focus recovery
Owner trace confirmed Explorer Run (#32770) -> Shell_TrayWnd -> calibrated DV2ControlHost after Win release while BBL skipped corrections. Classifier distinguishes unmodified Win+R and its release, deduplicates R repeats. Capture only visible shell-PID dialog with Run control ID 12298, then allow one standard SetForegroundWindow attempt within 650ms of release only if exact calibrated menu actually owns foreground and target remains valid. Other foreground changes, new keypress, mouse button held, dismissal, explicit Start click, or disable cancel recovery. No input injection, closing, thread attachment or continuous polling; Windows may refuse foreground activation. Desktop test needed.
