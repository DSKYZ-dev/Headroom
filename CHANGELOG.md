# Changelog

All notable changes to Headroom are recorded here.

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the project uses [Semantic Versioning](https://semver.org/).

## Unreleased

### Added

- **Performance page** with auto-detected hardware (CPU, cores, RAM, and every display adapter with vendor, dedicated/integrated type, VRAM, and driver), hybrid-graphics explanation, GPU routing, temp cleaner, and three optimization profiles.
- **Profiles**: **Standard** (25% RAM goal, normal cleanup), **Gaming** (40% RAM goal, high-performance GPU for the selected game, Windows Game Mode, high game priority, temp files older than 1 hour cleaned before play), and **Developing** (25% RAM goal, keeps browsers and chat apps open, temp files older than 24 hours).
- **Graphics routing**: per-game Windows GPU preference (`HKCU\Software\Microsoft\DirectX\UserGpuPreferences`, preserving other values), Windows Game Mode, and high process priority for the launched game in Gaming.
- **Temp cleaner**: scans and removes old files in user temp, Windows temp, and crash dumps, with profile age limits, read-only and in-use skips, empty-folder cleanup, and time budgets.
- **Optimize now** button that applies the active profile and reports what changed.
- **On-demand Xvirus engine** in the File Scanner: downloaded once on the first scan from the official GitHub release (SHA-256 verified), runs only while a scan is active, can be turned off or removed in Settings. Scan results now include an Xvirus signal card.
- **In-game overlay**: a small click-through panel at the top right of the main screen that shows RAM, CPU, and VRAM while a game started from Headroom is running. It hides when the game exits, never takes focus, scales with screen DPI, and can be turned off in Settings or the tray menu.
- **Themed tray menu** with a checked profile switcher (Standard, Gaming, Developing), an **In-game overlay** toggle, and a tray tooltip that shows the active profile and RAM percentage free.
- **Background performance work**: temp scan, temp clean, Optimize now, the pre-launch temp clean, and the game priority boost run on worker threads, so the window stays responsive and the game launch is never delayed.

### Changed

- The memory goal's Auto mode now follows the active profile (25% Standard/Developing, 40% Gaming).
- Settings now include an optimization profile picker, an **In-game overlay** toggle, and an Xvirus on-demand engine section.
- The Performance page keeps its busy state while temp scan, temp clean, and Optimize now run in the background; pre-launch cleanup is logged after the game starts.
- Tray activity and scan summaries mention profile, GPU, and cleanup actions.

### Removed

- All version numbers from the interface (title bar badge, sidebar, Settings About), the snapshot, and the README. The About section now shows the platform instead.
- "No telemetry" wording in the interface, replaced with plainer privacy text ("Private · Your data stays on this PC"). Headroom still collects no telemetry.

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

