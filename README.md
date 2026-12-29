<div align="center">

<img src="assets/brand/zero-aura-logo-dark.svg" alt="ZERO AURA" width="72" height="72" />

# ZERO AURA

A refined Windows experience, designed around you.

A lightweight, reversible Windows 11 personalization suite, Floating Dock, and frosted desktop widget experience designed to harmonize with [Project Zero](https://github.com/SoimulAuriu2/project-zero) without breaking Windows Update, Microsoft Defender, games, or boot security.

<p>
  <img src="https://img.shields.io/badge/Target-Windows_11_x64-18181B?style=flat-square&labelColor=111116" alt="Windows 11 x64" />
  <img src="https://img.shields.io/badge/Stack-.NET_4.7.2_%C2%B7_.NET_10_%C2%B7_WPF-5B46D9?style=flat-square&labelColor=111116" alt=".NET and WPF" />
  <img src="https://img.shields.io/badge/Protected-Defender_%C2%B7_Update_%C2%B7_Store-1F6F50?style=flat-square&labelColor=111116" alt="Defender, Update, Store Protected" />
  <img src="https://img.shields.io/badge/License-GPL--3.0-2B2B36?style=flat-square&labelColor=111116" alt="GPL-3.0 License" />
</p>

<p>
  <a href="https://github.com/SoimulAuriu2/project-zero">Project Zero</a> &nbsp;&middot;&nbsp;
  <a href="https://github.com/SoimulAuriu2/project-zero-control">Project Zero Control</a> &nbsp;&middot;&nbsp;
  <a href="https://github.com/SoimulAuriu2/project-zero-aura">ZERO AURA</a> &nbsp;&middot;&nbsp;
  <a href="#features">Features</a> &nbsp;&middot;&nbsp;
  <a href="#screenshots">Screenshots</a> &nbsp;&middot;&nbsp;
  <a href="#performance">Performance</a> &nbsp;&middot;&nbsp;
  <a href="#security-and-recovery">Security &amp; Recovery</a> &nbsp;&middot;&nbsp;
  <a href="CHANGELOG.md">Changelog</a> &nbsp;&middot;&nbsp;
  <a href="#building-from-source">Build from source</a> &nbsp;&middot;&nbsp;
  <a href="SECURITY.md">Security Policy</a>
</p>

</div>

---

Most desktop customization suites inject DLLs into `explorer.exe`, patch protected system files, burn idle CPU polling hardware, or make changes you cannot undo.

ZERO AURA takes a cleaner approach. It runs as a lightweight per-user desktop companion with explicit snapshot-based rollback. It never touches Secure Boot, BitLocker, Windows Hello, Microsoft Defender, Windows Update, or Microsoft Store. You can use it standalone on any Windows 11 PC or alongside [Project Zero](https://github.com/SoimulAuriu2/project-zero) and [Project Zero Control](https://github.com/SoimulAuriu2/project-zero-control).

## Project Zero Ecosystem

| Repository | Role |
| :--- | :--- |
| **[Project Zero (Zero Builder)](https://github.com/SoimulAuriu2/project-zero)** | Builds clean, bootable Windows 11 x64 ISOs from official Microsoft media without the ADK, with a native WinPE installer and first-boot setup. |
| **[Project Zero Control](https://github.com/SoimulAuriu2/project-zero-control)** | Portable post-install companion for SHA-256 in-place updates, update-safe icon syncing/tinting, reversible system tweaks, and Winget starter apps. |
| **[ZERO AURA](https://github.com/SoimulAuriu2/project-zero-aura)** | Optional, per-user desktop companion with zero `explorer.exe` DLL injection, adding a frosted Floating Dock, optional Custom Start Menu, 18 widgets, and snapshot rollback. |

---

## Screenshots

<p align="center">
  <img src="docs/screenshots/overview-dark.png" alt="ZERO AURA Personalization Center Overview" width="880" />
  <br />
  <sub>Personalization Center Overview with quick desktop toggles, silent startup, tray persistence, and fullscreen game auto-pause.</sub>
</p>

<p align="center">
  <img src="docs/screenshots/widgets-showcase.png" alt="18 Desktop Widgets and Floating Dock" width="880" />
  <br />
  <sub>All 18 widgets (Analog Clock, stacked Digital Clock, Battery Pill, CPU/GPU/RAM System Stats, Calendar, Focus Timer, Now Playing, Quick Notes, Weather, Storage, Network, Time Progress, To-do, World Clock, Countdown, Habits, Sun & Moon, and Breathe) with the Floating Dock.</sub>
</p>

<p align="center">
  <img src="docs/screenshots/dock-closeup.png" alt="Floating Dock close-up" width="760" />
  <br />
  <sub>Floating Dock close-up showing the unified Windows 11 logo, grounded wave magnification, native Windows tray button, Quick Settings, and clickable clock.</sub>
</p>

<p align="center">
  <img src="docs/screenshots/start-menu.png" alt="Optional Custom Start Menu" width="660" />
  <br />
  <sub>Optional frosted-glass Custom Start Menu with live search, pinned apps, virtualized app list, quick folders, and power menu.</sub>
</p>

<table>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/desktop-recovery.png" alt="Desktop and Recovery" />
      <br />
      <sub>Single-home Taskbar, Dock, optional Custom Start Menu, 9-card widget picker, and snapshot recovery.</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/themes-light.png" alt="Aura Light theme" />
      <br />
      <sub>Aura Light, Aura Dark, and Aura Lavender complete themes with live preview.</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/wallpapers-hyprland.png" alt="Wallpapers and Hyprland-style transitions" />
      <br />
      <sub>Curated 4K wallpapers with Grow, Wipe, Wave, Center, Outer, and Fade behind-icon transitions.</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/icons-sounds.png" alt="Icons and Sounds" />
      <br />
      <sub>Zero Aura, Mixed, Project Zero, and authentic Windows stock icon styles with live anodized tinting and soft original sounds.</sub>
    </td>
  </tr>
</table>

---

## Features

| Area | What it includes |
| :--- | :--- |
| **Themes & Appearance** | **Aura Dark**, **Aura Light**, and **Aura Lavender**, custom accent colors, typography choices, **5 mouse cursor packs** (including **W11 Concept Dark & Light** by Jepri Creations with animated `.ani` roles, Aura Dark/Light, and Windows Default), and reduced-motion / reduced-transparency accessibility controls. |
| **Floating Dock & Start Menu** | Pure anti-aliased WPF translucent glass capsule replacing the native Windows taskbar cleanly (automatically restored on disable, close, quit, session ending, or crash). Includes unified Windows 11 Start logo, **optional frosted-glass Custom Start Menu** (live search, `Ctrl+Shift+Enter` or right-click to run as administrator, pinned apps, virtualized app list, quick folders, power menu; native `Win` key stays intact), live Windows **Pin to taskbar** sync (`.lnk` + Store/UWP), grouped running apps with bounded icon caching, ~60ms `SetWinEventHook` refresh, exact native **Windows 11 system tray overflow** integration, Quick Settings (`Win+A`), and Notifications (`Win+N`). |
| **18 Desktop Widgets** | **To-do** (one list with the Start menu), **World Clock**, **Countdown**, **Habits** (7 days and streaks), **Sun & Moon** (daylight arc and moon phase, worked out on your PC), **Breathe** (a guided one-minute break), **Storage**, **Network Speed**, **Time Progress**, **Analog Clock**, **Digital Clock** (Serpantinum stacked `HH`/`mm` with bold date pill), **System Stats** (CPU, GPU 3D via native PDH, RAM, sparkline), **Calendar**, **Battery Pill** (smart throttled liquid wave), **Focus Timer** (Timer, Stopwatch, Pomodoro), **Now Playing** (Serpantinum-inspired card with album art, timeline bar, and live Windows 11 Global SMTC via `combase.dll`), **Quick Notes** (local only), and **Weather** (Open-Meteo, no API key, 20-minute cache, right-click city picker). |
| **0-100% Glass Opacity** | Custom slider and exact keyboard `%` input (`Enter` to apply, `Up`/`Down` arrows `±1%`, `Shift+Up/Down` `±5%`). Setting **`0%`** gives the clearest look: only as much light glass as your wallpaper needs to keep the text readable. |
| **Gaming & Daily Driver** | Desktop-only widgets pinned to `HWND_BOTTOM` with zero-idle occlusion sleep/wake. Exclusive and borderless-fullscreen game detection hides the Dock and pauses widgets automatically. Minimizes to system tray on close, supports silent `--tray` startup at login, and saves all preferences immediately. |
| **Shareable Presets** | Export and import `.aurapreset` workspace bundles containing theme, wallpaper, transition, icons, tint, cursors, sounds, taskbar layout, font, and widget positions. Validated strictly with zero script execution. |
| **Wallpapers & Transitions** | 16 curated 4K (`3840x2160`), laptop, lock-screen, and thumbnail wallpapers with behind-desktop-icons reveal animations (`Grow`, `Wipe`, `Wave`, `Center`, `Outer`, `Fade`). |
| **First-Run Setup Wizard** | Standalone `ZeroAuraFirstRun.exe` welcome wizard for clean installs or re-running from **Desktop & recovery**. |

---

## Performance

Measured live on Release `net472` x64 (`ZeroAuraPersonalization.exe`):

| Mode | Working Set RAM | Private RAM | Idle CPU |
| :--- | :--- | :--- | :--- |
| Active Settings Window | `224.5 MB` | `196.2 MB` | `~1.17%` sampled |
| Silent Tray Mode (`--tray`) | `149.5 MB` | `124.6 MB` | `0.13%` |

> The ~124.6 MB Private RAM footprint in silent tray mode is the deliberate trade-off for running as an isolated WPF companion with zero `explorer.exe` DLL injection and crash-safe snapshot rollback. ZERO AURA is 100% opt-in.

Optimization techniques used across the suite:
- Lazy-loaded preview bitmaps for themes, wallpapers, presets, and the in-app 34-icon preview grid (Zero Builder and Project Zero Control ship the full 46-icon pack; zero upfront decoding in `--tray` mode).
- Full preview cache unload + finalizer flush + working-set trim when minimizing to tray (drops tray Working Set from `~188 MB` to `149.5 MB` and Private RAM from `~160 MB` to `124.6 MB`).
- Bounded running-app icon cache in the Floating Dock (no `WM_GETICON` extraction during window enumeration), 5s background timer with 30s fallback pin check, and frozen brushes/shadows with `RenderingBias.Performance`.
- Cached `CurrentPid` and `WS_CAPTION`-first checks in `DesktopOcclusionMonitor`, skipping unnecessary `Process.GetProcessById` lookups.
- Ring geometry caching in `SystemStats`, adaptive 2s/4s polling in `Now Playing`, and throttled idle window-title fallback.
- Smart Battery widget throttling (10s idle / desktop AC, 350ms only while actively charging a laptop battery).
- Virtualized `ListBox` with lazy icon decoding in the optional Custom Start Menu.

---

## Security and Recovery

ZERO AURA preserves Microsoft Defender, Windows Update, Microsoft Store, Secure Boot, BitLocker, Windows Hello, and UAC.

### Does ZERO AURA modify DLLs or conflict with `sfc /scannow`?

No. ZERO AURA does **not** patch, replace, or inject into any protected Windows system DLL (`explorer.exe`, `shell32.dll`, `imageres.dll`, or kernel/boot binaries). All changes live strictly in per-user locations:

- Per-user registry values under `HKCU`
- Local application data and cached assets under `%LocalAppData%\ZeroAura\`
- Optional `desktop.ini` folder customization files
- Read-only Win32/WinRT system APIs (SMTC media info, PDH GPU counters, UI Automation for the native Windows tray overflow)

Because Windows Resource Protection (`sfc /scannow`) only scans protected OS system files, running `sfc /scannow` will pass without flagging, blocking, or deleting any ZERO AURA settings or files.

### Emergency taskbar recovery

If ZERO AURA is ever force-killed while replacing the native taskbar, you can restore the default Windows taskbar instantly by running:

```powershell
ZeroAuraPersonalization.exe --restore-taskbar
```

Normal close, quit, session ending, and unhandled crash paths also restore the native Windows taskbar automatically.

- Before modifying Windows settings, the theme engine records exact previous registry values and installed files into a restoration snapshot under `%LocalAppData%\ZeroAura\snapshots\`.
- **Undo last change** reverts the newest change, and **Restore** on an older one takes everything back to just before it; **Reset to stock** clears ZERO AURA-owned overrides, restores the native taskbar, and preserves personal files and Project Zero installations.
- Read the full policy in [SECURITY.md](SECURITY.md).

---

## Building from source

Requirements:
- [.NET 10 SDK](https://dotnet.microsoft.com/) (for `ZeroAura.Core`, `ZeroAura.ThemeEngine`, `ZeroAura.UI.Shared`, and `ZeroAura.Tests`)
- .NET Framework 4.7.2 Targeting Pack (for `ZeroAuraPersonalization.exe` and `ZeroAuraFirstRun.exe`)

```powershell
# Restore and build all 10 projects in Release mode
dotnet build "ZeroAura.sln" -c Release

# Run the full xUnit test suite (214 tests)
dotnet test "tests\ZeroAura.Tests\ZeroAura.Tests.csproj" -c Release --no-build
```

Outputs:
- `src\ZeroAura.Personalization\bin\Release\net472\ZeroAuraPersonalization.exe`
- `src\ZeroAura.FirstRun\bin\Release\net472\ZeroAuraFirstRun.exe`

---

## Repository layout

```text
zero-aura/
├── .github/workflows/           # CI build & test workflow
├── assets/                      # Brand SVGs/ICO, 4K wallpapers, icons, cursors, sounds, community presets
├── docs/screenshots/            # Verified rendered screenshots
├── src/
│   ├── ZeroAura.Core/           # Models, design tokens, validation, icon tint engine
│   ├── ZeroAura.ThemeEngine/    # Manifest catalog, snapshots, transaction apply & rollback
│   ├── ZeroAura.UI.Shared/      # Shared styles, spring physics, Dock, Widgets, SMTC, GPU, Weather, Pin watcher
│   ├── ZeroAura.Personalization/# .NET 4.7.2 WPF Personalization Center & tray daemon
│   └── ZeroAura.FirstRun/       # .NET 4.7.2 WPF First-Run Setup Wizard
├── tests/ZeroAura.Tests/        # xUnit test suite (214 tests)
├── tools/ZeroAura.AssetGen/     # Asset generation tooling
├── LICENSE                      # GNU General Public License v3.0
└── SECURITY.md                  # Security design & vulnerability reporting
```

---

## Credits and legal notice

- Companion to [Project Zero](https://github.com/SoimulAuriu2/project-zero) and [Project Zero Control](https://github.com/SoimulAuriu2/project-zero-control).
- Widget aesthetic inspiration includes [ilyamiro/serpantinum](https://github.com/ilyamiro/serpantinum) for stacked Material clock typography and desktop widget clarity.
- Optional **Windows 11 Cursors Concept (Tailless)** dark and light cursor packs created by [Jepri Creations](https://www.deviantart.com/jepricreations) ([original DeviantArt page](https://www.deviantart.com/jepricreations/art/Windows-11-Cursors-Concept-HD-v2-890672103)), bundled with attribution under the author's redistribution agreement.
- Optional weather data is provided by [Open-Meteo](https://open-meteo.com/) and approximate IP lookup by [ipwho.is](https://ipwho.is/).
- Windows, Windows 11, Microsoft Defender, Microsoft Store, and Windows Update are trademarks of Microsoft Corporation. ZERO AURA is an independent open-source project and is not affiliated with Microsoft Corporation.
- Released under the [GNU General Public License v3.0](LICENSE).
