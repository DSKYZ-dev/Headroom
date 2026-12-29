# Changelog

All notable changes to Headroom are recorded here.

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the project uses [Semantic Versioning](https://semver.org/).

## 1.0.0 - 2026-12-29

First public-ready release by **DAFE Productions**.

### Added

- **Overview** with a live memory budget, goal marker, radial memory gauge, game plan, system pulse sparkline, "Needs a look" summary, and recent activity.
- **Processes** with memory/CPU sorting, category filters, search, safety classifications, reasons for every recommendation, and protected badges.
- **Safe app parking**: fixed allowlist plus publisher signature verification, per-app "Always keep", "Park only", "Start game", saved sessions, automatic restore after restarting Headroom, and exact-identity checks before ending or parking processes.
- **Startup & security**: read-only audit of `Run`/`RunOnce` keys, Startup folders, and scheduled tasks (including hidden tasks, shortcut targets, and multi-action entries), plus Windows Defender health and SecurityCenter2 antivirus products.
- **File Scanner**: SHA-256 fingerprint, file-type and PE heuristics, Authenticode signature inspection, on-demand Windows Defender scan with `-DisableRemediation`, verdict cards, signal list, scan history, and optional VirusTotal v3 hash lookup and confirmed upload.
- **VirusTotal API key storage**: validated 64-character keys encrypted with Windows DPAPI for the current user, plus an optional `VIRUSTOTAL_API_KEY` environment override.
- **Game library** with automatic detection for Steam, Epic Games, and Overwatch/Battle.net, custom game entries, and locally extracted cover art served through the `art.headroom.local` virtual host.
- **Settings and About**: always-keep list, cloud-check key management, local data path, and version information.
- **DAFE Productions branding**: custom mark and lockup in the title bar, boot splash, Settings About card, tray tooltip, hero banner, and `assets/brand/` exports.
- **Tray integration**: optional hide-to-tray when your game starts, "Restore parked apps and open", and exit. Polling pauses while hidden.
- **Professional repository layout**: source in `src/Headroom/`, interface in `ui/`, WebView2 SDK and licenses in `vendor/webview2/`, build output in ignored `dist/`, one-step `build.cmd`, Desktop shortcut script, and CI build workflow.
- **Documentation**: README with real screenshots, architecture, safety model, build guide, credits, third-party notices, security policy, and license.

### Security

- WebView2 host objects disabled; navigation restricted to `https://headroom.local`; external links limited to an allowlist of Microsoft and VirusTotal support hosts.
- DevTools and browser context menus stay disabled unless `HEADROOM_DEBUG_PORT` is set.
- No telemetry, accounts, automatic updates, or background network calls other than optional, explicitly configured VirusTotal lookups.

### Known limits

- Windows 10/11 x64 only.
- No installer or automatic updater; build with `build.cmd` and run `dist\Headroom.exe`.
- Automatic game detection covers Steam, Epic Games, and Overwatch/Battle.net only; other titles can be added manually as an executable.
- Parking terminates apps rather than asking them to save; unsaved work can be lost.
- Startup audit is read-only and does not disable entries.
- The File Scanner is a second-opinion tool, not a real-time antivirus.

