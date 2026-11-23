# BetterBarLuxe development plan

Base: [Renbo2024/better-bar](https://github.com/Renbo2024/better-bar), commit `154480b0182fe6c9f8445e02fb93a0623ff55fef`.
The original licence and third-party notices remain in the repository.

## Phase 0 — safe development baseline
- [x] Import source from the matching upstream revision.
- [x] Configure the `bblbuild` Windows self-hosted CI workflow.
- [x] Isolate BBL user settings, themes, quick-launch paths and startup entry.
- [x] Allow Windows/Start11 to handle the Windows key (default).
- [ ] Confirm build and tests on the actual Windows runner.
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
