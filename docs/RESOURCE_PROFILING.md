# BBL resource profiling

The Start11 compatibility overlay is deliberately unchanged. Reduced GPU is the default for new/older preferences; full-resolution Hardware remains selectable. Software is experimental and may affect Start11 or increase CPU/RAM. Restart after changing modes.

## Repeatable comparison

1. Close BBL and record idle DWM dedicated/shared GPU memory in Task Manager Details.
2. Start BBL with the same monitors, bars, wallpaper, widgets and Start11 setting. Wait 60 seconds; close settings and other BBL menus.
3. Record BBL and DWM dedicated/shared GPU memory, BBL working set, private commit, CPU, and GPU engine. Repeat three times per mode. In Advanced > Resource usage, Refresh shows a separate snapshot of process RAM and managed heap (settings itself adds overhead).
4. Repeat with blur off, then blur on, and with the BBL built-in Start menu opened and closed. For Start11, test its menu and Windows key, native taskbar suppression, wake/display changes and both monitors.
5. Compare medians against the baseline commit, rather than manually trimming the working set. No measured savings are asserted until tested.

## Implementation scope

- Reuse GDI capture bitmap for each active bar; release at blur stop/close. Pool scratch pixel arrays; clear desktop pixels on return.
- Reduced GPU/software modes area-average captures to half width/height. Physical layout and WPF blur radius remain unchanged. This reduces source texture size, not necessarily WPF effect render-target or DWM surface sizes.
- Coalesce concurrent search crawls and reuse identical entry snapshots. Initial builds may reuse a snapshot completed in the previous five seconds; explicit reloads and watcher refreshes re-enumerate. All Apps uses the same sorted snapshot. Native Start11 buttons no longer eagerly build BBL search on startup. Separate button scoring and custom filters remain.
- Advanced mode selection and manual diagnostics; no continuous profiling overhead.

Follow-up: measure effect render-target allocations, icon retention and removed-button search service lifecycle; consider CPU preblur or native overlays only with separate visual/Start11 regression testing.

## Scripted capture

From the repository root, run `powershell -ExecutionPolicy Bypass -File tools/Measure-BblResources.ps1 -Seconds 60 -OutputPath baseline.csv`. Repeat after switching rendering modes. WDDM counter availability depends on the OS/driver and English performance-counter names; unavailable GPU data is blank, not reported as zero. The script samples BBL and DWM separately and does not attribute DWM memory exclusively to BBL.

## Second allocation pass

Each active blur workspace now retains exact-size pixel storage and a reusable GDI surface. Reduced modes attempt direct HALFTONE StretchBlt into half-sized storage, falling back to full CopyFromScreen + reusable downsampling if the direct result is invalid. A dispatcher-owned WriteableBitmap is updated only when visible pixel hashes change. Normal reduced-mode bars back off to at most 10 FPS after eight identical captures and immediately restore configured cadence on change; auto-hide animation cadence is unchanged. Advanced diagnostics expose cumulative capture/upload/unchanged/fallback counts, GC commit and allocation totals. All Applications no longer preloads when the favorites pane opens.

## Menu and search lifetime

Start menu shell icon work now uses the existing single STA worker, with cancellation on close and on search result replacement; no per-icon thread storm. All Apps data is dropped when its menu closes. Search indexes are built on demand, kept warm while a menu/settings page subscribes, and evicted after two minutes without a subscriber or use (checked every 30 seconds on the existing monitor poll). First opening a cold built-in menu may show its existing indexing/loading state. Disposal clears snapshots and stops filesystem watchers. No forced GC or working set trimming.
