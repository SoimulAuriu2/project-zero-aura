# Security Policy

## Supported Versions

Only the latest release on the `main` branch is actively maintained. Check the latest commit or release before reporting an issue in an older build.

## Security Design

ZERO AURA is built around strict safety guarantees:

- **No protected system file patching:** System DLLs such as `imageres.dll`, `shell32.dll`, and `explorer.exe` are never modified or injected into. Icons apply strictly through per-user registry overrides and `desktop.ini` files.
- **No boot-logo or kernel modifications:** Secure Boot, BitLocker, Windows Hello, and boot integrity are left untouched.
- **Core Windows protections preserved:** Microsoft Defender, Windows Update, Microsoft Store, UAC, DirectX, and core system services remain enabled.
- **Per-user defaults and explicit rollback:** Every theme apply records modified registry values and ZERO AURA-owned files in an explicit restoration snapshot so changes can be reverted without touching personal files or unrelated customizations.
- **Read-only integrations:** Windows taskbar pin syncing, SMTC media reading, GPU PDH counters, and desktop occlusion hooks are read-only and never delete or alter Windows shortcuts.
- **No arbitrary script execution from presets or themes:** Theme manifests and `.aurapreset` archives are validated strictly for schema and safe asset paths. No embedded scripts or executables are executed.
- **Network privacy:** The optional Weather widget uses Open-Meteo (no API key required) with a 20-minute local cache in `%LocalAppData%\ZeroAura\weather-cache.json`. It only runs when the Weather widget is enabled.
- **Updates:** GitHub is contacted only when you click "Check for updates". A download is installed only if it matches the release's `SHA256SUMS.txt`.

## Verifying Releases

Release builds may be unsigned, so Windows SmartScreen can warn on first run. Before running a downloaded archive:

1. Check the public [GitHub Actions workflow](https://github.com/SoimulAuriu2/project-zero-aura/actions/workflows/build.yml) for the corresponding commit or tag.
2. Compare the download SHA-256 hash against the published `SHA256SUMS.txt`:

   ```powershell
   Get-FileHash .\ZeroAura-win-x64.zip -Algorithm SHA256
   ```

3. Or build directly from source using the commands in [README.md](README.md).

## Reporting a Vulnerability

Please report security issues privately using GitHub's **Report a vulnerability** button on the repository's Security tab. Do not open a public issue first.

Include the version or commit SHA, your Windows 11 build number, reproduction steps, expected versus actual behavior, and relevant logs (with personal files, tokens, or passwords removed).

## Scope

Security issues include unintended file or registry modification outside ZERO AURA's declared scope, unsafe privilege escalation, path traversal in `.aurapreset` or theme manifest handling, or changes that weaken Windows security settings without user consent.

Normal bugs, visual tweaks, and feature requests belong in regular GitHub Issues.
