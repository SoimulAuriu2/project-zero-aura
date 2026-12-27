# Changelog

All notable changes to **ZERO AURA** are documented in this file. Every released version is listed individually from newest to oldest.

## [1.6] - 2026-12-27

### Added
- **Live-blur Liquid Glass Start Menu**: Rebuilt the optional 2-pane Start Menu with real live-blur Acrylic glass, a working live opacity slider, uncapped Apps/Files listings, and automatic Windows account photo loading.
- **Win32 layered GDI wallpaper transitions**: Upgraded behind-icon wallpaper reveal animations with smoother layered GDI rendering, fixed the wallpaper Replay animation, and persisted/restored the selected wallpaper across app restarts.
- **Startup App identity**: Added proper Startup App identity registration for clean Windows Task Manager / Startup Apps display.
- **Widget menu & input styling**: Added rounded `AuraTextBoxStyle` styling and styled `MenuItem` submenu `Popup` templates for the widget Background menu.

### Performance
- Eliminated Start Menu typing lag using async icon loading, cached blur frames, and `Send`-priority Win-key focus handling.
- Added GPU-cached spring rise animations and pixel-smooth scrolling across the Start Menu and Personalization Center.

## [1.0.0] - 2026-12-27

### Added
- **Themes, cursors, and wallpapers**: Complete **Aura Dark**, **Aura Light**, and **Aura Lavender** themes with accent color and typography controls, 5 cursor packs (including Jepri Creations' Windows 11 Concept Dark & Light cursors with animated `.ani` roles), and 14 curated 4K wallpapers with behind-icon reveal transitions (`Grow`, `Wipe`, `Wave`, `Center`, `Outer`, `Fade`).
- **Floating Dock & native tray integration**: Translucent anti-aliased WPF capsule replacing the native Windows taskbar without flash, with grounded wave magnification, live Windows **Pin to taskbar** sync, grouped running apps, Quick Settings (`Win+A`), Notifications (`Win+N`), and the native Windows 11 system tray overflow above the chevron.
- **Optional Custom Start Menu**: Frosted Liquid Glass / DWM Acrylic launcher with live search, pinned apps grid, virtualized all-apps list, quick folders, and power menu while keeping native `Win+` shortcuts intact.
- **9 desktop widgets**: Analog Clock, stacked Digital Clock, Battery Pill, System Stats (CPU, GPU 3D via PDH, RAM), Calendar, Focus Timer (Timer, Stopwatch, Pomodoro), Now Playing (Global SMTC media info and timeline), Quick Notes (local only), and Weather (Open-Meteo, no API key, 20-minute local cache) with `0-100%` glass opacity and fullscreen game auto-pause.
- **Shareable `.aurapreset` bundles & First-Run wizard**: Strictly validated preset import/export with zero script execution, plus standalone `ZeroAuraFirstRun.exe` setup wizard.
- **Release packaging pipeline**: GitHub Actions workflow builds `ZeroAura-win-x64.zip` and `SHA256SUMS.txt` on version tags (`v*`) and publishes them to GitHub Releases.

### Performance
- Lazy-loaded preview bitmaps for themes, wallpapers, presets, and the in-app 34-icon preview grid with zero upfront decoding in `--tray` mode.
- Full preview cache unload, finalizer flush, and working-set trim on minimize to tray (`149.5 MB` Working Set / `124.6 MB` Private RAM / `0.13%` idle CPU measured in Release `net472` x64).
- Bounded running-app icon cache, cached `CurrentPid` / `WS_CAPTION`-first occlusion checks, adaptive polling for Now Playing and Battery, and virtualized Start Menu app list.

### Security
- Zero `explorer.exe` DLL injection and zero protected system file patching (`sfc /scannow`, Secure Boot, BitLocker, Windows Hello, Microsoft Defender, Windows Update, and Microsoft Store stay intact).
- Explicit per-user snapshot rollback under `%LocalAppData%\ZeroAura\snapshots\`, **Reset to stock**, and automatic taskbar restore on close, quit, session end, crash, or `ZeroAuraPersonalization.exe --restore-taskbar`.
