# ZERO AURA Theme Format (`theme.json`)

ZERO AURA themes are strictly **declarative data manifests**. A theme cannot run scripts, executables, or arbitrary registry commands.

## File Structure

Each theme resides in `assets/themes/<theme-id>/`:

```text
assets/themes/<theme-id>/
├── theme.json       # Required declarative manifest
└── preview.png      # Required 1280x720 desktop preview image
```

## Schema (`schemaVersion: "1.0"`)

```json
{
  "schemaVersion": "1.0",
  "id": "aura-dark",
  "name": "Aura Dark",
  "version": "1.0.0",
  "author": "Zero Aura Design Team",
  "description": "Deep graphite canvas with dark slate surfaces and muted ice-blue accents.",
  "tagline": "A refined Windows experience, designed around you.",
  "appearanceMode": "Dark",
  "supportedWindowsMinBuild": 22000,
  "palette": {
    "canvas": "#121418",
    "surface": "#1A1D24",
    "elevated": "#222630",
    "sidebar": "#15181E",
    "borderHairline": "#2B303C",
    "borderStrong": "#3C4354",
    "inkPrimary": "#F2F4F8",
    "inkSecondary": "#9EA6B8",
    "inkMuted": "#8A92A6",
    "accentPrimary": "#82ACD9",
    "accentHover": "#97BCE3",
    "accentSoft": "#1E2938",
    "accentHighlight": "#6A96C4",
    "onAccentInk": "#0F1217",
    "success": "#4CC38A",
    "warning": "#E5B454",
    "danger": "#E57382",
    "translucentSurface": "#CC1A1D24"
  },
  "assets": {
    "desktopWallpaper4K": "wallpapers/4k/aura-dark-obsidian-veil.png",
    "desktopWallpaperLaptop": "wallpapers/laptop/aura-dark-obsidian-veil.png",
    "lockScreenWallpaper": "wallpapers/lockscreen/lockscreen-aura-dark.png",
    "previewImage": "themes/aura-dark/preview.png",
    "userAvatar": "brand/user-avatar-dark.png",
    "iconPackDirectory": "icons/aura-default",
    "soundPackManifest": "sounds/soundpack.json",
    "cursorScheme": "Windows Default"
  },
  "preferences": {
    "defaultTaskbarStyle": "MinimalTranslucent",
    "enableTransparency": true,
    "cornerRadius": 12,
    "enableSounds": true,
    "iconMode": "ZeroAura"
  },
  "requiredOptionalComponents": []
}
```

## Validation & Security Rules

`ThemeManifestValidator.Validate(manifest, assetsRootDir)` enforces:

1. **Identifier format:** lowercase kebab-case (`^[a-z0-9][a-z0-9-]{1,48}$`).
2. **Semantic version:** `MAJOR.MINOR.PATCH`.
3. **Windows 11 floor:** `supportedWindowsMinBuild >= 22000`.
4. **Hex validation & WCAG AA contrast:** Every palette color must be valid `#RRGGBB` or `#AARRGGBB`, and `inkPrimary/canvas`, `inkSecondary/surface`, and `onAccentInk/accentPrimary` must each achieve `>= 4.5:1`.
5. **Safe relative paths only:** Rejects drive letters, rooted paths, UNC paths, null bytes, and `..` directory traversal.
6. **Allowlisted extensions:** Only `.png`, `.jpg`, `.jpeg`, `.ico`, `.cur`, `.ani`, `.wav`, and `.json` are permitted. Scripts and binaries (`.ps1`, `.bat`, `.cmd`, `.exe`, `.dll`, `.vbs`, `.js`, `.msi`, `.reg`, etc.) are unconditionally rejected.
7. **Containment check:** When `assetsRootDir` is provided, every canonicalized path must remain inside `assetsRootDir` and exist on disk.

## Adding a New Theme

1. Add wallpapers (or reuse existing entries in `assets/wallpapers/`).
2. Create `assets/themes/<your-id>/theme.json` and a `1280x720` `preview.png`.
3. Run `dotnet test "D:\Project Zero\Zero Aura\ZeroAura.sln" -c Release` to verify manifest validity, contrast ratios, and asset integrity.
