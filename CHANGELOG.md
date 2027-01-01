# Changelog

All notable changes to **ZERO AURA** are documented in this file. Every released version is listed individually from newest to oldest.

## [1.7.2] - 2027-01-01

### Fixed
- Right-click menus no longer end up behind the floating Dock.

## [1.7.1] - 2026-12-31

### Fixed
- The Dock and desktop widgets come back by themselves if something minimizes them; before, they stayed as small slivers along the bottom of the screen.

## [1.7.0] - 2026-12-30

### Added
- Right-click the Start button in the Dock to open Task Manager.

### Fixed
- Start menu and search: every row now gets its icon, also after scrolling with the scrollbar or arrow keys, and an icon that failed to load is tried again.
- Apps that only have a Desktop shortcut, such as games and portable apps, are now listed in the Start menu and search.
- Running apps without a window icon, such as some apps run as administrator, now show the icon of their program file in the Dock.

## [1.6.9] - 2026-12-30

### Added
- Live wallpapers: six included loops of NASA footage and your own videos, under the normal wallpapers, with the same reveal animations. They play muted behind the desktop icons, pause while windows cover the desktop, and on laptops can play only while plugged in.

## [1.6.8] - 2026-12-30

### Fixed
- Widgets no longer sit on top of an app that was at the back of the window order.
- Widgets now pause while covered or while a game is full screen, as intended; this had never started.

## [1.6.7] - 2026-12-30

### Added
- **Now Playing** in the Start menu has a live seek bar you can drag, skip buttons, the app's icon and cover, and sound bars that move while music plays.
- Errors and each Start menu opening are written to the log.

- A previous-track button on the Start menu's Now Playing card.

### Changed
- Open apps keep their place in the Dock, and the Dock shows all of them instead of ten.

### Fixed
- The Dock no longer freezes when a busy app is minimised or restored, and can bring Task Manager back.
- Dock previews and the settings window are drawn on the CPU, so they no longer come up empty.
- "Slide Dock away" and the Windows key work again as before.
- Undo records are written before each change, so an interrupted apply, restore or reset can still be undone. A failed reset puts its changes back.
- A failed restore no longer leaves the buttons disabled.
- Importing a preset never replaces one of yours.
- Folder icons you had set yourself come back when ZERO AURA icons are cleared, and a failure of the administrator step is reported.
- A to-do or habit that cannot be saved now says so.
- Restarting as administrator no longer risks ending with no app running.
- "Close window" is hidden for administrator apps, where it could do nothing.
- The log is appended to instead of rewritten, and the tray menu no longer logs an error when it closes.
- A failed save of Quick notes and a shortcut that cannot be opened now say so.
- The Start menu says how many pinned apps do not fit, and four tasks no longer push "Add a task" out of sight.
- The seek bar keeps the song's length when a player (Firefox, LibreWolf) stops sending it, and is wider.
- The cover follows the song in browsers that swap the picture after the title.
- A slow player no longer skips two songs.

## [1.6.6] - 2026-12-29

### Added
- **Dock window previews:** Hovering a Dock app with multiple open windows now displays live DWM thumbnail previews above the Dock. Click a thumbnail to focus that window, or close it with the close button (turns red on hover).

## [1.6.5] - 2026-12-29

### Fixed
- **Floating dock tuck-away after right-click:** Right-clicking an area of the dock without a context menu no longer leaves the dock stuck open. The dock now tracks the actual `ContextMenu` (`MenuAt` / `IsOpen` / `Closed`) instead of relying on `ContextMenuOpening`/`Closing` events.

## [1.6.4] - 2026-12-29

### Added
- Six widgets: To-do (the same list as in the Start menu), World Clock, Countdown, Habits, Sun & Moon, and Breathe, a guided one-minute break. What you write in them stays on this PC and is never part of a shared preset.

- Right-click an app in the Start menu or its search for Run as administrator, Open file location and Uninstall (opens the Windows list of installed apps). `Ctrl+Shift+Enter` and `Ctrl+Shift+click` run it as administrator.

### Changed
- Widgets no longer cover each other. One that is added or dropped on top of another moves to the closest free place; locked widgets stay where they are.
- Clear widgets (0% background) keep a light glass that is as strong as the wallpaper behind them needs, and their colors stay colors instead of fading to grey.
- The Start menu shows the four newest open tasks and no longer deletes the oldest one when a fifth is added.
- The Start menu rises further, starts moving at once and lands softly, in about a quarter less time and without slow or uneven frames.
- The glass behind the Start menu is prepared while the Windows key is still down, so the menu starts moving sooner. The first opening after starting the app is quicker too.

### Fixed
- The Windows taskbar no longer comes back over the dock after Explorer restarts, for example when icons are changed.
- The hidden-icons popup stays above its arrow when a tray app closes while it is open.
- PowerShell and other apps started from the dock or Start menu no longer open in Zero Aura's own folder.
- Closing the Start menu with Alt+F4 no longer makes the next opening fail.
- The Focus Timer's tab bar stayed dark on a light widget and could not be read.
- Pressing the Windows key or the dock's Start button quickly several times ignored some presses. Every press now counts, and one during the animation turns it around.
- Text in the Start menu could look soft, most of all right after pressing a Recent Activity card. It now sits on whole pixels and stays sharp.

## [1.6.3] - 2026-12-29

### Added
- **The dock makes room**: it slides away when an app window reaches into its place, so nothing low on the screen is covered. Rest the pointer on the bottom edge of the screen to bring it back. It stays while you use it or while the Start menu is open. Can be turned off under Desktop & recovery.
- Three widgets: Storage (free space per drive), Network Speed, and Time Progress (day, month and year).
- ZERO AURA opens on the page it was last on, also from its dock icon.

### Changed
- The see-through Start menu tones down only the bright parts of what is behind it and uses clearer small text, so it can be read over light wallpapers. This also works for the light theme over dark wallpapers.
- The Start menu opens without stutter: its blur and shadow are drawn once per opening instead of again on every change, and the first opening is prepared in the background. It also needs much less memory.
- Widgets use less CPU: a stopped Focus Timer and a battery that is not charging no longer redraw, the clock dial is drawn once and reused, and GPU load is read every 4 seconds instead of 2.
- Memory that isn't being used is handed back to Windows 30 seconds after the Start menu was last open.
- Errors the app recovers from by itself are now written to the log, once per kind, so problems can be traced.

### Fixed
- Widgets with little or no background could not be read over a bright wallpaper. Their text, bars and icons now follow the part of the wallpaper behind them, and small labels are stronger.
- The accent color and icon color boxes could keep dark text after switching from the light to the dark theme.
- The Start menu left out real apps such as Get Help, and listed some Windows tools twice under different names.
- File search in the Start menu found nothing for names with an underscore and could give up on rare names; it now answers almost at once.
- An update download that lost its connection waited forever. It now stops after 30 seconds and can be tried again.

## [1.6.2] - 2026-12-29

### Fixed
- **Wallpaper transitions play under the desktop icons**: Added the Windows 10/11 compatibility manifest that layered child windows need. Without it the animation fell back to a popup covering the icons.
- **Wallpaper is applied during the reveal**: The real wallpaper is set on the first frame and the reveal covers Explorer's own fade, so the old wallpaper no longer flashes back at the end.

### Changed
- Reveals run on their own render thread with soft edges, the swww/awww easing curve, a real wavy `Wave`, and per-monitor cropping. Switching again mid-reveal continues from the current frame.
- Widgets can be locked, resized by dragging the bottom-right corner (or from the Size menu), and moved to any monitor. A widget whose monitor is unplugged moves to a visible screen and goes back when the monitor returns.
- The floating dock appears on every monitor.
- Add your own images under Wallpapers > My wallpapers. They stay on this PC and use the same transitions.
- Presets: a Create preset button, your own wallpaper and widget sizes are included, and your weather city, Windows user name and photo metadata are left out.
- The version is shown in the sidebar, with a button that updates the app from GitHub after checking the download's checksum.
- After a crash the error is written to the log and the app starts again in the tray.
- Fixed: applying a preset restarted Explorer (black screen) and asked for administrator rights.
- Fixed: changing icons restarted Explorer (black screen) and asked for administrator rights. Icons now refresh in place; plain folders and drives, which need admin rights, are a separate checkbox.
- Restore now undoes every change made since the chosen snapshot, also brings back ZERO AURA's own settings, widgets and dock, and can itself be undone.
- Snapshots have clear names ("Applied preset ...", "Changed wallpaper to ..."), and the list shows the latest 3 with a Show all button.
- Fixed: the widget resize corner disappeared before the pointer reached it.
- Fixed: the dock showed ZERO AURA as open while it was only in the tray.
- Fixed: blurry text in the tray menu and right-click menus. Checked menu items now show a tick.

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
