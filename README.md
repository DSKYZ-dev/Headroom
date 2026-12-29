<p align="center">
  <img src="assets/brand/dafe-mark.svg" width="96" height="96" alt="DAFE Productions logo">
</p>

<h1 align="center">Headroom</h1>

<p align="center">
  <strong>More RAM for your game. Clear answers about what is running on your PC.</strong><br>
  <em>See what is using memory, safely park optional apps, audit startup security, and scan files before you trust them.</em>
</p>

<p align="center">
  <img alt="License: MIT" src="https://img.shields.io/badge/LICENSE-MIT-CDF564?style=for-the-badge&labelColor=0D1214">
  <img alt="Platform: Windows 10 and 11" src="https://img.shields.io/badge/PLATFORM-WINDOWS%2010%20%7C%2011-6FE3C0?style=for-the-badge&labelColor=0D1214">
  <img alt="Made by DAFE Productions" src="https://img.shields.io/badge/MADE%20BY-DAFE%20PRODUCTIONS-CDF564?style=for-the-badge&labelColor=0D1214">
</p>

<p align="center">
  <img src="docs/media/hero-banner.png" alt="Headroom banner: More RAM. Less waiting. Overview screen with memory budget, game plan, and system pulse." width="100%">
</p>

**Headroom** is a lightweight, local-first Windows desktop app from **DAFE Productions**. It shows how much memory is actually available for your next game, recommends only optional apps that can be safely parked and reopened, explains what starts with Windows, detects your hardware and routes your games to the right GPU, cleans old temp files, shows RAM, CPU, and VRAM in a small in-game overlay, and checks a file's signature, Defender result, Xvirus result, and VirusTotal reputation before you open it.

Headroom runs as a normal user (`asInvoker`), needs no account, sends no telemetry, and keeps its data on your PC.

---

## Why Headroom

- **Closing apps by hand is guesswork.** Browsers, chat clients, and sync tools quietly hold gigabytes. Headroom measures what each one uses and turns that into a simple memory budget.
- **"RAM cleaners" are often careless.** Killing the wrong `svchost`, a game launcher, or an anti-cheat service can break Windows, your session, or your game. Headroom has an explicit protection model and refuses to touch anything it cannot classify safely.
- **Parking should be reversible.** Headroom records how an allowed app was started, closes it by exact process identity, saves the session to disk, and reopens it when you finish playing — even if Headroom or Windows restarts in between.
- **Security checks should explain themselves.** Every process flag, startup entry, and scan verdict lists the signals behind it. A flag is a reason to review, not proof of malware.
- **Local means local.** Process data, startup data, scan history, and settings stay in `%LOCALAPPDATA%\Headroom`. VirusTotal is optional and only runs after you add a key; file uploads happen only after you confirm them.

---

## A look inside

<p align="center">
  <img src="docs/media/overview.png" alt="Headroom Overview: memory budget with a goal marker and available memory gauge, game plan for Overwatch, system pulse with CPU load, needs-a-look card, and recent activity." width="860">
</p>

| Processes | Startup & security |
| :---: | :---: |
| <img src="docs/media/processes.png" alt="Processes screen with categories, memory use, CPU load, safety classification, and protection badges."> | <img src="docs/media/startup-security.png" alt="Startup & security screen with antivirus health tiles and a combined list of startup apps and scheduled tasks."> |
| **File Scanner** | **Games** |
| <img src="docs/media/file-scanner.png" alt="File Scanner showing a completed scan of notepad.exe with a Looks safe verdict, Defender result, signature, SHA-256, and VirusTotal status."> | <img src="docs/media/games.png" alt="Games screen showing Overwatch with real cover art and the always-protected list."> |

<p align="center">
  <img src="docs/media/settings.png" alt="Settings dialog with Always keep, VirusTotal cloud checks, and the About Headroom section showing the DAFE Productions logo." width="760">
</p>

All screenshots above were captured from Headroom running on Windows 11 with a clean test profile. The host name and user path were replaced with `NITRO-5` and `User`, and the name of one flagged startup item was replaced with `Startup script`, for privacy. Overwatch cover art is read from the locally installed game.

> Note: the screenshots in `docs/media/` show an earlier interface. The current build no longer shows version labels or the "No telemetry" wording; the sidebar footer now reads "Private · Your data stays on this PC". The Performance page, the profile picker and tray switcher, Xvirus controls, the in-game overlay, and the background temp scan/clean are newer than these screenshots.

---

## Features

### Memory budget and game plan

The Overview answers one question first: **do you have enough memory for your game?**

- **Available now** shows free physical memory against total RAM, next to a goal marker on the memory bar and a radial gauge. The goal is Auto (25% of RAM in Standard and Developing, 40% in Gaming) or a fixed GB target chosen in Settings.
- **Game plan** picks your selected game and estimates what parking its optional apps would free (`Available now` → `After parking`).
- **System pulse** tracks CPU load, process count, memory in use, and uptime.
- **Needs a look** surfaces flagged startup items and unusual processes, with a direct link into Startup & security or Processes.
- **Recent activity** keeps a short local timeline of scans, parked apps, launches, and restores.

### Profiles, graphics, and temp cleanup

The **Performance** page turns one PC into three tuning profiles. Switch profiles there, in Settings, or directly from the right-click tray menu.

| Profile | Memory goal | App parking | Graphics | Temp clean |
| --- | --- | --- | --- | --- |
| **Standard** | 25% of RAM free | Parks optional apps when you play | Windows chooses the GPU | Files older than 72 hours |
| **Gaming** | 40% of RAM free | Parks optional apps, high priority for the game | High-performance GPU for your game, Windows Game Mode on | Files older than 1 hour, auto-clean before play |
| **Developing** | 25% of RAM free | Keeps browsers and chat open while you work | Windows chooses the GPU | Files older than 24 hours |

- **Hardware auto-detection.** Reads your CPU, cores, RAM, and every display adapter (vendor, dedicated or integrated, VRAM, driver) from Windows. No setup and no bundled database.
- **Hybrid graphics, honestly.** A laptop with two different GPUs (for example NVIDIA RTX + AMD Radeon) uses both, but Windows cannot pool two different cards into one faster card. Headroom shows which card is the game GPU and which saves power, then registers your selected game in Windows Graphics Settings (`GpuPreference=2`, the same setting as Settings > System > Display > Graphics) so games always open on the dedicated card.
- **Game Mode and priority.** The Gaming profile turns on Windows Game Mode and raises the launched game's process priority while it runs. Switching back to Standard or Developing undoes only the GPU preferences and Game Mode change that the Gaming profile made; settings you chose yourself in Windows are left alone.
- **Optimize now.** Applies the active profile in one click: graphics preference, Game Mode, and a temp clean with a short summary of what changed.
- **Temp cleaner.** Scans and deletes only old files (older than the profile's age limit) in your user temp folder, the Windows temp folder, and the crash dump folder. Open or read-only files are skipped, empty folders are removed, and nothing outside those folders is touched.
- **Never freezes while it works.** Temp scan, temp clean, and Optimize now run on background worker threads, so the window stays responsive and shows a busy state until the work finishes. The pre-launch temp clean and the game priority boost also run in the background and never delay the game launch.

### In-game overlay

- While a game started from Headroom is running, a small panel at the top right of your main screen shows **RAM** (used % and GB free), **CPU** (total load and thread count), and **VRAM** (used GB on the game's GPU and its total).
- **Click-through and never in the way.** Mouse clicks pass through the panel to the game, and it never takes focus from the game. It shows for the active session, hides a few seconds after the game exits, and turns off completely when the toggle is off.
- **Toggle it in Settings or the tray menu.** **In-game overlay** is on by default under Settings → After you press Play, and in the right-click tray menu.
- **Windowed and borderless games.** The panel is topmost, so it stays visible over windowed and borderless games. Games that switch the display to exclusive fullscreen can cover it.

### Safe app parking

Headroom only recommends parking apps that are **both** on a fixed allowlist and **signed by their expected publisher**.

- **Allowlist, not guesswork.** The optional list covers common browsers, chat and call apps, music players, cloud sync clients, and Adobe helpers (`src/Headroom/Catalog.cs`).
- **Publisher verified.** The executable must carry a valid Authenticode signature from the expected vendor before it can be parked.
- **Developing profile keeps work apps.** Browsers and chat apps stay open under the Developing profile, even though they are normally parkable.
- **Park only** closes selected optional apps and opens a session without launching the game. **Start game** does the same and launches the selected title.
- **Reversible by design.** Headroom stores the executable path, arguments, working folder, memory freed, and process count for each parked app. **Restore parked apps** reopens them when you are done.
- **Survives restarts.** Session state is saved atomically to `config.json` (with a `.bak` fallback). Parked apps stay recorded even if you close Headroom and come back later.
- **Always keep.** Mark any optional app as "Always keep" to exclude it from plans.

### Process explorer

- Live list of running processes with memory, CPU, type, publisher, and safety recommendation.
- Filters for **All**, **Can park**, **Needs review**, **Apps**, **Background**, and **Protected**.
- Search by name, path, or publisher; press `/` to jump to the search field.
- Process details show signature status, command line, start time, and why Headroom classified the process.
- Ending a process is re-verified against its **PID, image name, and start time** so a recycled PID cannot be hit by mistake. Protected processes cannot be ended from Headroom.
- Send any suspicious process straight to the File Scanner, or open its file location.

### Startup & security

A read-only audit of what runs automatically and whether your antivirus is healthy.

- Lists **startup apps** from `HKCU`/`HKLM` `Run` and `RunOnce` keys (including 32-bit views) and both Startup folders, and **scheduled tasks** from Task Scheduler (including hidden tasks).
- Recognizes disabled entries through Windows' `StartupApproved` keys and task state.
- Reports **publisher/signature trust** for each target, resolves shortcuts, expands environment variables, and inspects multi-action tasks.
- Checks **Windows Defender** health via WMI (`root\Microsoft\Windows\Defender`): real-time protection, antivirus state, signature age, and tamper protection, plus products from `root\SecurityCenter2` when available.
- Shows a combined, filterable list with **Needs review** and **Disabled** views. Details explain each signal and let you scan the file or open its folder.
- Nothing on this page changes your startup configuration. Disable items in Windows Settings or Task Scheduler if you decide to remove them.

### Game library with real local art

- Detects **Steam** games from the registry, `libraryfolders.vdf`, and `appmanifest_*.acf` files.
- Detects **Epic Games** titles from launcher manifests.
- Detects **Overwatch / Battle.net** installations.
- Add any other game manually by choosing its `.exe`.
- Cover art is extracted locally from game executables and Steam caches, then served to the interface through the `art.headroom.local` virtual host. Game art is never uploaded or redistributed.

### File Scanner

Check a file before you trust it. The scanner runs five stages and shows its work:

| Stage | What happens |
| --- | --- |
| **Fingerprint** | Streams the file to compute its SHA-256 hash. |
| **Identity** | Checks the file extension against the real header (MZ/PE, ZIP, 7-Zip, Office, media, scripts), reads version info, and verifies the Authenticode signature. |
| **Static checks** | Looks for double extensions, mismatched file types, unsigned software in risky folders, broken signatures, and script traits. |
| **Windows Defender** | Runs an on-demand scan with `MpCmdRun.exe -Scan -ScanType 3 -File "<path>" -DisableRemediation` (45-second limit). |
| **Xvirus (on-demand)** | Runs the open-source Xvirus command-line engine only while you scan a file. It never runs in the background. The engine downloads once on your first scan (about 190 MB, GitHub release, SHA-256 verified) into `%LOCALAPPDATA%\Headroom\xvirus`, then scans locally with the network cloud option off. You can turn it off or remove the engine in Settings. |
| **VirusTotal (optional)** | Looks up the SHA-256 hash first. If the file is unknown, you can confirm an upload (up to 650 MB) after Headroom re-checks that the file has not changed. |

**Verdicts:** Clean, Looks safe, Unverified, Suspicious, Malicious, or Unverified when checks are incomplete. Each result includes the reason, a signature card, Defender status, Xvirus status, cloud reputation, SHA-256 fingerprint, and signals. Recent scans are saved locally.

The VirusTotal API key is validated (64 hex characters) and encrypted with **Windows DPAPI** for the current user. No key means local-only checks and no network calls to VirusTotal.

### Settings and privacy

- **Optimization profile**: Standard, Gaming, or Developing.
- **Memory goal**: Auto keeps the active profile's share of RAM free (25% or 40%), or pick a fixed target in GB.
- **After you press Play**: **Hide Headroom to the tray** (on by default) moves the window out of the way when your game starts so it does not take focus. **In-game overlay** (also on by default) shows the RAM, CPU, and VRAM panel while a game started from Headroom runs. Click the tray icon to bring Headroom back; the themed tray menu can open Headroom, restore parked apps, switch profile, toggle the overlay, or exit.
- **Tray details**: hovering the tray icon shows the active profile and the percentage of RAM free (for example `Headroom - Gaming - 34% RAM free (5.6 GB)`), refreshed every few seconds. Right-click opens a dark menu that matches the app, with a check mark on the active profile and on **In-game overlay** when it is on.
- **Xvirus on-demand engine**: use the toggle, see whether the engine is installed, or remove its files. Nothing is downloaded until your first scan.
- **Always keep** list for optional apps.
- **VirusTotal cloud checks**: save or clear an encrypted API key.
- **About Headroom**: platform (Windows 10 and 11), cloud-check state, data folder location, and the DAFE Productions mark.
- Closing the window exits Headroom. Parked apps and sessions stay saved on disk.
- No analytics, no crash uploads, no accounts, no background updater.

---

## Quick start

### Requirements

- Windows 10 or Windows 11 (64-bit)
- [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) (included with Windows 11 and most up-to-date Windows 10 systems)
- To build from source: .NET Framework 4.x (the `csc.exe` that ships with Windows)

### Build and run

```bat
git clone https://github.com/DSKYZ-dev/Headroom.git
cd Headroom
build.cmd
dist\Headroom.exe
```

`build.cmd` compiles the C# host, copies the WebView2 DLLs, bundles the interface, and writes everything to `dist\`. The build output is ignored by Git.

Create or refresh the Desktop shortcut:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\create-shortcut.ps1
```

The shortcut points to `dist\Headroom.exe` with `dist\` as its working folder and the app icon as its icon.

### Where your data lives

| Path | Contents |
| --- | --- |
| `%LOCALAPPDATA%\Headroom\config.json` | Settings, optional-app keep list, custom games, active session, scan history, activity. |
| `%LOCALAPPDATA%\Headroom\config.json.bak` | Previous good copy, used if the main file cannot be read. |
| `%LOCALAPPDATA%\Headroom\logs\headroom.log` | Local error and diagnostic log. |
| `%LOCALAPPDATA%\Headroom\WebView2\` | WebView2 browser profile and cache for the interface. |
| `%LOCALAPPDATA%\Headroom\art\games\` | Extracted game icons and cover art. |
| `%LOCALAPPDATA%\Headroom\xvirus\` | On-demand Xvirus engine and signatures (about 190 MB), created on your first file scan. Remove it from Settings at any time. |

Delete that folder to reset Headroom completely. Nothing else is left behind.

### Keyboard shortcuts

| Keys | Action |
| --- | --- |
| `Ctrl+1` … `Ctrl+6` | Switch between Overview, Processes, Performance, Startup & security, File Scanner, and Games. |
| `/` | Focus the search field on the Processes or Startup lists. |
| `Esc` | Close the open dialog or drawer. |

---

## How it works

```mermaid
flowchart LR
    UI["WebView2 UI - HTML, CSS, vanilla JS"] <-->|JSON messages| Host["C# host - WinForms on .NET Framework 4.x"]
    Host --> PE["ProcessEngine - classification and plans"]
    Host --> SS["StartupSecurityEngine - Run keys, tasks, Defender WMI"]
    Host --> PC["PerformanceCenter - profiles, hardware, GPU preference, temp cleaner"]
    Host --> OV["OverlayForm - click-through RAM, CPU, VRAM panel"]
    Host --> FS["FileScanner - hash, static checks, Defender, Xvirus, VirusTotal"]
    Host --> GL["GameLibrary and GameArt - detect, launch, extract icons"]
    PE --> CFG["ConfigStore - LocalAppData/Headroom"]
    SS --> CFG
    PC --> CFG
    FS --> CFG
    GL --> CFG
    FS -.->|Key plus confirmation| VT["VirusTotal API v3"]
    FS -.->|First scan only| XV["Xvirus release on GitHub"]
```

- **One native window.** A small .NET Framework WinForms host (`src/Headroom/`) owns the window, tray icon, native file pickers, and WebView2 control. Everything you see is local HTML, CSS, and JavaScript in `ui/`, with no frontend build step or CDN.
- **Locked-down bridge.** The UI loads from the `https://headroom.local` virtual host. Host objects are disabled, navigation is restricted to that origin, DevTools are off unless `HEADROOM_DEBUG_PORT` is set, and external links are limited to an allowlist of Microsoft and VirusTotal support hosts.
- **Light polling.** The UI requests a snapshot every 2.2 seconds only while visible. Polling pauses when Headroom is hidden in the tray or minimized. Startup entries are cached for 60 seconds and Defender health for 15 seconds, so the snapshot loop stays cheap.
- **Background work.** Temp scans, temp cleaning, Optimize now, the pre-launch temp clean, and the game priority boost run on worker threads. The interface shows a busy state for Performance page work, and launching a game never waits for cleanup or the boost.
- **Small native overlay.** The in-game panel is a separate borderless, click-through WinForms window that samples RAM, CPU, and GPU adapter counters on a timer and only paints the latest reading. It never captures input or the screen and makes no network calls.
- **Explicit actions only.** Parking, restoring, ending a process, scanning, saving keys, and changing settings happen only when you ask for them. Headroom never parks apps on startup.
- **64-bit, no elevation.** The manifest requests `asInvoker`. A per-user mutex keeps one instance running.

The full component map, bridge protocol, classification rules, and storage format are in **[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)**.

---

## Documentation

| Document | What it covers |
| --- | --- |
| [Architecture](docs/ARCHITECTURE.md) | Components, UI bridge, snapshot lifecycle, process classification, parking/session flow, startup engine, scanner pipeline, data storage, and source map. |
| [Safety model](docs/SAFETY.md) | What Headroom will never close, how optional apps are verified, parking and restore guarantees, scoring tables, scanner verdict rules, privacy, and known limits. |
| [Build guide](docs/BUILD.md) | Requirements, build and shortcut commands, output layout, environment variables, debugging, updating WebView2, and release checklist. |
| [Credits](docs/CREDITS.md) | Bundled third-party software, licenses, the on-demand Xvirus engine, evaluated antivirus repositories (none bundled), trademarks, and services. |
| [Security policy](SECURITY.md) | How to report a vulnerability privately and what is in scope. |
| [Changelog](CHANGELOG.md) | Release history in Keep a Changelog format. |
| [Third-party notices](THIRD_PARTY_NOTICES.md) | Consolidated license and notice texts for shipped components. |
| [License](LICENSE) | MIT License, © 2026 DAFE Productions. |

### Environment variables

| Variable | Purpose |
| --- | --- |
| `HEADROOM_DATA_DIR` | Use a different data folder instead of `%LOCALAPPDATA%\Headroom`. Useful for testing and portable profiles. |
| `HEADROOM_UI_DIR` | Load the interface from a custom folder instead of `ui\` next to the executable. |
| `HEADROOM_DEBUG_PORT` | Enable WebView2 DevTools and remote debugging on a local port, for example `9333`. Development only. |
| `VIRUSTOTAL_API_KEY` | Supply a VirusTotal API key through the environment. When set, it takes priority over the encrypted key in Settings. Development only; the value is stored in plain text by whatever sets the variable. |

### Tested configuration

Headroom was validated on Windows 11 Home (build 26H2), x64, with 16 GB RAM and 12 logical processors (AMD Ryzen 5 240 with Radeon 760M graphics and an NVIDIA GeForce RTX 5050 Laptop GPU). During testing it enumerated about 250 processes, 10 startup entries, and 216 scheduled tasks without administrator rights, extracted real Overwatch cover art from the local Battle.net install, detected both GPUs, completed real Defender and Xvirus scans of `notepad.exe`, and cleaned temp files with the profile rules. Results vary by PC and installed software.

---

## Safety model at a glance

Headroom is built to make fewer mistakes than a manual task-killer, not to replace your judgment.

- **Never parked or ended from Headroom:** core Windows processes, security products, game launchers and anti-cheat, display/audio/input helpers, Headroom itself, the WebView2 runtime, processes Headroom cannot inspect, and any process tied to a game or its install folder.
- **Optional apps only:** a fixed image-name allowlist plus a valid, trusted signature from the expected publisher. Mark any of them "Always keep" to exclude it.
- **Parking closes apps.** Headroom terminates the verified processes; it does not ask them to save. Save open work before parking. Restore reopens the executable and retries without arguments if needed, but the app may not recover the exact previous state.
- **Restore is best effort.** If the executable is missing, Headroom reports it. If the app is already open, it skips it.
- **Heuristics are not verdicts.** A process or startup item is flagged only after a score reaches 35/100. The exact signals are always shown. Scan suspicious files with Windows Defender or VirusTotal before deleting or ending anything.
- **Temp cleaning is scoped.** Only files older than the active profile's age limit are deleted, and only inside your user temp folder, the Windows temp folder, and the crash dump folder. Files in use or marked read-only are skipped, and empty folders are removed.
- **Graphics and Game Mode changes are per-user.** Headroom only writes your own Windows settings: the per-app GPU preference for the selected game, Windows Game Mode, and the game's process priority while it runs. It never edits game files or GPU drivers.
- **Xvirus runs on demand.** The engine is downloaded once from the official GitHub release (hash verified) when you scan a file, runs only during that scan, and never starts with Windows or runs in the background.
- **The overlay is passive.** It only reads memory, processor time, and GPU adapter counters, passes mouse clicks through, never takes focus, never captures the screen or keyboard, and makes no network calls. It only shows while the overlay toggle is on and a game started from Headroom is running.
- **The scanner is a second opinion.** It combines signature checks, local static checks, Defender's on-demand scan, the Xvirus engine, and optional VirusTotal reputation. It is not a real-time antivirus, does not remediate or delete files, and a clean result is not a guarantee.
- **VirusTotal is opt-in and uploads are public.** Files uploaded to VirusTotal can be shared with security companies and researchers. Never upload private documents, passwords, or personal data.

Read **[docs/SAFETY.md](docs/SAFETY.md)** before relying on Headroom for anything important.

---

## Project structure

```text
Headroom/
├─ .github/workflows/build.yml     # CI: build and upload dist artifact
├─ assets/
│  ├─ brand/                       # DAFE Productions mark and lockup (SVG + PNG) + usage notes
│  └─ headroom.ico                 # Application and tray icon
├─ docs/
│  ├─ media/                       # Real app screenshots and hero banner
│  ├─ ARCHITECTURE.md
│  ├─ BUILD.md
│  ├─ CREDITS.md
│  └─ SAFETY.md
├─ scripts/
│  └─ create-shortcut.ps1          # Updates the Desktop shortcut to dist\Headroom.exe
├─ src/Headroom/                   # C# host (WinForms, WebView2 bridge, engines)
│  ├─ Profiles.cs                  # Standard, Gaming, and Developing profiles
│  ├─ Performance.cs               # Hardware detection, GPU preference, Game Mode, temp cleaner
│  ├─ OverlayForm.cs               # Click-through in-game overlay for RAM, CPU, and VRAM
│  └─ XvirusEngine.cs              # On-demand Xvirus engine download and scan
├─ ui/                             # Interface: index.html, css/, js/, fonts/ (DAFE mark copied at build time)
├─ vendor/webview2/                # WebView2 SDK 1.0.4443.33 DLLs + license, notice, nuspec
├─ vendor/xvirus/                  # MIT license text for the on-demand Xvirus engine
├─ build.cmd                       # One-step release build into dist\
├─ CHANGELOG.md
├─ LICENSE
├─ README.md
├─ SECURITY.md
└─ THIRD_PARTY_NOTICES.md
```

`dist/` is generated by `build.cmd` and is not tracked. Agent notes, local profiles, and build artifacts are excluded by `.gitignore`.

---

## Credits and third-party projects

Headroom is designed and built by **DAFE Productions**. It stands on a small set of well-known components, and it learned from a few open-source security projects without bundling them.

### Shipped with Headroom

| Component | Version | License | Use |
| --- | --- | --- | --- |
| [Microsoft Edge WebView2 SDK](https://learn.microsoft.com/microsoft-edge/webview2/) | 1.0.4443.33 | Microsoft WebView2 license (BSD-3-Clause style) + third-party notices | Renders the local HTML interface inside the native window. The SDK DLLs and license texts live in `vendor/webview2/` and are copied to `dist/`. The Evergreen WebView2 Runtime is installed by Windows, not bundled. |
| [Manrope](https://github.com/googlefonts/manrope) | Variable | SIL Open Font License 1.1 | Interface sans-serif font (`ui/fonts/manrope.woff2`). |
| [JetBrains Mono](https://github.com/JetBrains/JetBrainsMono) | Variable | SIL Open Font License 1.1 | Monospace font for hashes, versions, and labels (`ui/fonts/jetbrains-mono.woff2`). |

Full license texts and notices are in **[THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)** and in `vendor/webview2/` and `ui/fonts/`.

### Downloaded on demand — Xvirus

| Component | License | Use |
| --- | --- | --- |
| [Xvirus](https://github.com/danisss9/Xvirus) | MIT (Copyright (c) 2026 Dani Santos) | On-demand scanning engine in the File Scanner. Headroom does not bundle Xvirus in the repository or build. On your first scan, Headroom downloads the official self-contained Xvirus CLI release (`XvirusSDK_5.3.0`, Windows x64) from GitHub, checks its SHA-256, and stores it in `%LOCALAPPDATA%\Headroom\xvirus` together with its signatures. It runs only during a scan you start. Its license is kept in `vendor/xvirus/LICENSE.txt` and copied to `dist/licenses/Xvirus-LICENSE.txt`. |

### Evaluated for future antivirus work — not bundled

While designing the File Scanner, the author reviewed these open-source security projects. **No source code, binaries, signatures, or models from any of them are included in Headroom.** Windows Defender remains the built-in scanning engine, with Xvirus as the optional on-demand second engine.

| Project | License | Why it was reviewed |
| --- | --- | --- |
| [ClamAV](https://github.com/Cisco-Talos/clamav) | GPL-2.0 | A mature, widely used open-source antivirus engine. A proven second-opinion option, with the obligations that come with GPL code. |
| [Rempart](https://github.com/Mitras310/Rempart) | GPL-3.0 | A new Windows antivirus with ETW monitoring, AMSI script checks, and a YARA interpreter. Useful as a reference for behavior monitoring. |
| [Sentinel](https://github.com/psihijatrija/Sentinel) | MIT | A .NET Framework EDR prototype using ETW telemetry and behavior rules. Reviewed as a learning reference only. |

More detail, including each project's stack and why it was or was not adopted, is in **[docs/CREDITS.md](docs/CREDITS.md)**.

### Services and trademarks

- **VirusTotal** is an optional third-party service. Headroom uses the VirusTotal API v3 only when you supply your own API key. Headroom is not affiliated with VirusTotal or Google.
- **Game names, logos, and cover art** are trademarks of their respective owners. Headroom reads art from locally installed games for display inside the app and does not redistribute game assets. The screenshots in this README show Overwatch art from the author's local installation.

---

## License

Headroom is released under the **[MIT License](LICENSE)**.

```text
Copyright (c) 2026 DAFE Productions
```

Third-party components remain under their own licenses. See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

<p align="center">
  <img src="assets/brand/dafe-mark.svg" width="44" height="44" alt="DAFE Productions mark"><br>
  <strong>Built with care by DAFE Productions.</strong><br>
  <sub>Headroom · Windows 10 &amp; 11 · Local-first</sub>
</p>
