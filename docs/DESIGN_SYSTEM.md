# ZERO AURA Design System

**Product:** ZERO AURA  
**Parent Platform:** PROJECT ZERO  
**Tagline:** *"A refined Windows experience, designed around you."*

## Design Philosophy

ZERO AURA is designed to feel like a calm, cohesive desktop operating system rather than a noisy theme pack or gaming mod.

- **Airy, tactile restraint:** Layered surfaces separated by crisp 1 px hairlines rather than heavy shadows or glowing borders.
- **Restrained color:** Warm ivory, soft pearl, deep graphite, and dark slate paired with muted ice blue, soft lavender, and optional muted cyan.
- **Legibility first:** Every theme palette and optional accent preset passes WCAG AA contrast (`>= 4.5:1` for secondary ink, muted labels, and button text; `>= 7.0:1` for primary body ink).
- **Safe branding only:** Zero boot-logo patching. Brand visuals strictly cover the application emblem, optional WinPE backdrop (`winpe-aura-bg.jpg`), Lock Screen artwork, and user profile avatars.

## Color Tokens

### Aura Light (`aura-light`)
| Token | Hex | Role |
| :--- | :--- | :--- |
| `canvas` | `#F7F5F0` | Warm ivory window canvas |
| `surface` | `#FDFCF9` | Pearl content surface |
| `elevated` | `#FFFFFF` | Elevated controls & cards |
| `sidebar` | `#F1EFE9` | Navigation rail |
| `borderHairline` | `#E4E0D6` | Subtle structural dividers |
| `borderStrong` | `#CFCAC0` | Control outlines |
| `inkPrimary` | `#1B1D22` | Headings & primary copy |
| `inkSecondary` | `#505664` | Body descriptions |
| `inkMuted` | `#5E6574` | Metadata & captions |
| `accentPrimary` | `#4275A0` | Muted ice-blue accent |
| `onAccentInk` | `#FFFFFF` | Text on primary accent |

### Aura Dark (`aura-dark` — Flagship)
| Token | Hex | Role |
| :--- | :--- | :--- |
| `canvas` | `#121418` | Deep graphite window canvas |
| `surface` | `#1A1D24` | Dark slate content surface |
| `elevated` | `#222630` | Elevated controls & cards |
| `sidebar` | `#15181E` | Navigation rail |
| `borderHairline` | `#2B303C` | Subtle structural dividers |
| `borderStrong` | `#3C4354` | Control outlines |
| `inkPrimary` | `#F2F4F8` | Headings & primary copy |
| `inkSecondary` | `#9EA6B8` | Body descriptions |
| `inkMuted` | `#8A92A6` | Metadata & captions |
| `accentPrimary` | `#82ACD9` | Muted ice-blue accent |
| `onAccentInk` | `#0F1217` | Text on primary accent |

### Aura Lavender (`aura-lavender`)
| Token | Hex | Role |
| :--- | :--- | :--- |
| `canvas` | `#F6F4FA` | Soft pearl window canvas |
| `surface` | `#FCFBFD` | Soft white content surface |
| `elevated` | `#FFFFFF` | Elevated controls & cards |
| `sidebar` | `#EFEBF6` | Navigation rail |
| `borderHairline` | `#E2DCEB` | Subtle structural dividers |
| `borderStrong` | `#C9C1D9` | Control outlines |
| `inkPrimary` | `#1F1B29` | Headings & primary copy |
| `inkSecondary` | `#564F68` | Body descriptions |
| `inkMuted` | `#645B78` | Metadata & captions |
| `accentPrimary` | `#6E5E9C` | Muted lavender accent |
| `onAccentInk` | `#FFFFFF` | Text on primary accent |

### Optional Accent Presets
- **Muted Ice Blue:** Light `#4275A0` / Dark `#82ACD9`
- **Soft Lavender:** Light `#6E5E9C` / Dark `#B0A2DB`
- **Muted Cyan:** Light `#3B7A87` / Dark `#72B6C4`
- **Warm Silver:** Light `#59606E` / Dark `#B5BDC9`

## Typography

| Role | Font Family | Size | Weight | Line Height |
| :--- | :--- | :--- | :--- | :--- |
| Display Title | `Segoe UI Variable Display, Segoe UI` | 28 px | SemiBold | 34 px |
| Page Title | `Segoe UI Variable Display, Segoe UI` | 22 px | SemiBold | 28 px |
| Section Title | `Segoe UI Variable Display, Segoe UI` | 15.5 px | SemiBold | 22 px |
| Body Copy | `Segoe UI Variable Text, Segoe UI` | 13.5 px | Regular | 20 px |
| Caption / Meta | `Segoe UI Variable Small, Segoe UI` | 12 px | Regular | 17 px |
| Code / Hex | `Cascadia Mono, Consolas` | 12 px | Regular | 18 px |

## Corner Radii & Materials

- **Cards & Containers:** `12 px` (`AuraRadiusCard`)
- **Controls & Buttons:** `8 px` (`AuraRadiusControl`)
- **Status Pills & Toggles:** `999 px` (`AuraRadiusPill`)
- **Window Backdrops:** Native Windows 11 DWM Mica (`DWMWA_SYSTEMBACKDROP_TYPE = 2`), Mica Alt (`4`), or Acrylic (`3`) with automatic solid fallback when Windows Transparency is disabled, High Contrast is active, or the user enables **Reduced Transparency**.

## Motion & Accessibility

- **GPU-composited only:** Animate `Opacity`, `ScaleTransform`, and `TranslateTransform` (never `Width`, `Height`, or `Margin`).
- **Interruptible:** Every animation uses `HandoffBehavior.SnapshotAndReplace` so rapid input seamlessly redirects mid-flight.
- **Easing curve:** Strong ease-out `cubic-bezier(0.23, 1, 0.32, 1)`.
- **Timings:** Button press `Scale 0.97` (`90 ms` down / `140 ms` up); view enter `200 ms` from `Scale 0.97` + `TranslateY 8 px` + `Opacity 0` (never `scale(0)`).
- **Keyboard actions:** High-frequency hotkey-triggered surfaces (such as the optional Start Launcher) open instantly (`0 ms`).
- **Reduced Motion:** Automatically honors `SystemParameters.ClientAreaAnimation` and an explicit in-app toggle, switching entrances to calm `120 ms` opacity cross-fades.
