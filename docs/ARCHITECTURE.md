# Architecture

This document describes how Headroom 1.0.0 is put together: the native host, the local web interface, the message bridge, each engine, and how data moves between them.

## Design goals

1. **Small and native.** One executable, one window, no installer, no admin rights, no runtime dependencies beyond .NET Framework 4.x and the WebView2 Runtime that ships with Windows.
2. **Boring where it matters.** Parking closes processes; the code re-verifies process identity immediately before acting and records enough information to reopen apps later.
3. **Explainable results.** Every classification, flag, and scan verdict carries the signals that produced it.
4. **Cheap at idle.** Snapshot polling pauses when hidden, and expensive sources (Task Scheduler, WMI, signatures) are cached.
5. **Local-first.** State is a single JSON file in `%LOCALAPPDATA%\Headroom`. The only application-level network client talks to the optional VirusTotal API.

## Repository map

```text
src/Headroom/             C# host (compiled by build.cmd)
  Program.cs              Entry point, single-instance mutex, global error logging
  MainWindow.cs           WinForms shell, WebView2 setup, tray, window and file-dialog methods
  HeadroomApp.cs          Action dispatcher, snapshot builder, sessions, parking, settings
  ProcessEngine.cs        Process sampling, classification, game plan, memory metrics
  Catalog.cs              Static safety lists, optional-app allowlist, regex rules
  StartupSecurity.cs      Run keys, startup folders, Task Scheduler, Defender/SecurityCenter2
  FileScanner.cs          Hash, static checks, Defender scan, VirusTotal, verdicts, history
  GameLibrary.cs          Game detection, selection, custom games, launching
  GameArt.cs              Local cover-art extraction and caching
  Native.cs               Win32, WMI, Authenticode/WinVerifyTrust helpers, signatures
  Config.cs               AppConfig, ConfigStore, atomic load/save, log file
  JsonUtil.cs             JSON serialization helpers and JObj builder
  app.manifest            asInvoker, Windows compatibility, DPI awareness

ui/                       Interface copied next to the executable as dist/ui
  index.html              Shell, SVG icon sprite, CSP, navigation, title bar, boot screen
  css/                    base, layout, overview, processes, startup, scanner, games, modals, drawer
  js/                     core, app, overview, processes, drawer, startup, scanner, games, settings
  fonts/                  Manrope and JetBrains Mono (WOFF2) with OFL texts

assets/                   Application icon; brand/ holds DAFE mark and lockup sources + usage notes
vendor/webview2/          WebView2 SDK 1.0.4443.33 DLLs, license, notice, nuspec
scripts/                  Desktop shortcut helper
docs/                     Architecture, safety, build, credits, media
```

The C# host is compiled directly with the .NET Framework `csc.exe` into a single 64-bit WinForms executable. There is no MSBuild project, package restore, or JavaScript bundler.

## Runtime model

### Process and window

- `Program.Main` creates a named mutex `Local\Headroom_SingleInstance_v1`. A second launch shows a short message and exits.
- Unhandled UI and domain exceptions are appended to `%LOCALAPPDATA%\Headroom\logs\headroom.log`; a UI exception shows a dialog that reminds the user parked apps are still saved.
- The host resolves the interface folder from `HEADROOM_UI_DIR` or `ui\` beside `Headroom.exe`, and exits with a clear dialog if the folder is missing.
- `MainWindow` is a borderless dark form. The HTML title bar draws the app name, DAFE Productions badge, "Local only" indicator, and window buttons. Window drag, resize edges, minimize, maximize, and close go through host methods.
- `asInvoker` in `app.manifest` means Headroom never prompts for administrator rights.

### WebView2 setup

- The browser profile lives in `%LOCALAPPDATA%\Headroom\WebView2`, or under `HEADROOM_DATA_DIR` when overridden.
- `https://headroom.local` is mapped to the local `ui` folder; `https://art.headroom.local` is mapped to `<data dir>\art`.
- Loading the UI from a virtual HTTPS origin lets the interface use a strict Content Security Policy (`default-src 'self'`, no inline scripts, no remote fonts or images).
- Host objects are disabled. All native work goes through JSON messages.
- DevTools, the default context menu, and browser accelerator keys stay off unless `HEADROOM_DEBUG_PORT` is set. With the variable set, WebView2 starts with `--remote-debugging-port=<port>` for local debugging.
- Navigation away from `https://headroom.local/` is canceled. The URL is handed to `TryOpenExternal`, which allows only `https://` links on: `virustotal.com`, `www.virustotal.com`, `docs.virustotal.com`, `support.microsoft.com`, `www.microsoft.com`, `learn.microsoft.com`, and `go.microsoft.com`.
- New-window requests are blocked and routed through the same external-link check.

### Tray behavior

Closing the window exits Headroom; parked sessions remain saved in `config.json`. When **Hide Headroom to the tray** is enabled (the default) and a game starts, the interface calls `window.hideToTray`. The host hides the window, removes it from the taskbar, sends `ui.command` with `hostHidden`, and the interface pauses polling. The tray menu has:

- **Open Headroom** — shows the window.
- **Restore parked apps and open** — shows the window and sends a `restoreSession` UI command.
- **Exit Headroom** — closes the host.

While hidden, the WebView does not request snapshots, so Headroom uses no polling CPU during play. Polling resumes on `hostShown` or when the window regains focus.

## Host–interface bridge

### Requests and responses

The interface calls `HR.api(method, params)`, which posts:

```json
{ "id": "req_12", "method": "process.details", "params": { "pid": 1234, "startTicks": 638000000000000000 } }
```

The host (`MainWindow.OnWebMessage`) dispatches to `HeadroomApp.Handle` or the window-specific `HandleExtra` and replies:

```json
{ "id": "req_12", "ok": true, "result": { } }
```

or

```json
{ "id": "req_12", "ok": false, "error": { "code": "not_parkable", "message": "That app is not running, or it cannot be parked right now." } }
```

Requests are processed on the UI thread. Long-running work is pushed to background tasks where needed (file scans, uploads, signature checks) and reports progress through events.

### Methods

| Group | Methods |
| --- | --- |
| App | `app.getSnapshot`, `app.copy`, `app.pickFile`, `app.pickExecutable`, `app.openExternal` |
| Window | `window.minimize`, `window.toggleMaximize`, `window.close`, `window.beginDrag`, `window.beginResize`, `window.hideToTray`, `window.show`, `window.state` |
| Scanning and security | `scan.run`, `security.refresh` |
| Processes | `process.details`, `process.end`, `process.setAlwaysKeep`, `process.openLocation` |
| Games | `games.detect`, `games.select`, `games.add`, `games.remove` |
| Sessions | `session.apply`, `session.park`, `session.launchGame`, `session.end` |
| Settings | `settings.update`, `settings.saveKey`, `settings.clearKey` |
| File Scanner | `file.scan`, `file.upload` |

### Events

The host pushes two event types with `PostWebMessageAsJson`:

- `file.scan` — `{ scanId, status, stepIndex, progress, message, result? }` for running, uploading, upload_error, done, and error states.
- `ui.command` — `hostHidden`, `hostShown`, or `restoreSession`.

### Snapshot lifecycle

The interface calls `app.getSnapshot` on load and then every 2.2 seconds while visible. The response contains:

- `system` — host name, OS name, CPU name, logical cores, total/available/used memory, CPU load, uptime, and a short CPU/memory history for the sparkline.
- `processes`, `summary`, `review` — classified process samples, counts by category, and up to six top review items.
- `plan` — selected game, parkable groups (app key, name, memory, processes), total bytes, projected free memory, goal bytes, and shortfall.
- `games`, `selectedGameId`, `activeGame` — library entries, selection, and any currently running game.
- `session` — active parked-app session, if any.
- `security` — startup apps, scheduled tasks, antivirus products, Defender health, counts, and task availability/error state.
- `settings` — free-goal mode, always-keep list, cloud-key hint and state.
- `activity`, `scanHistory` — recent timeline entries and recent file scans.

Expensive work is memoized inside the engines, so a normal poll mostly reads process memory counters and cached data.

## Components

### ProcessEngine

`ProcessEngine.Scan(selectedGameId, force)` produces the memory, process, game, and plan data for each snapshot.

1. **Memory and system pulse** — reads physical memory totals from Win32, CPU load and uptime, samples logical processors, and keeps a small in-memory history for the Overview chart.
2. **Process sampling** — takes process ID, image name, executable path, private bytes, working set, CPU time, start time, and whether the process owns a window. It uses Win32/WMI (`Win32_Process`) to enrich command lines and starts when direct access is unavailable.
3. **Classification** — each process passes through the ordered pipeline described in [SAFETY.md](SAFETY.md): game relation → protected names in believable locations → optional allowlist + trusted signature → suspicion score → default category (`App`, `Background`, or `Unknown`).
4. **Plan building** — optional apps with recommendation `park` are grouped by app key. A group holds every matching process, its executable path, its launch arguments and working directory (when available), and its total memory. The plan excludes apps marked **Always keep**.
5. **Game activity** — checks whether a selected game or another known game is running. Matches are protected and marked `game`.

`ProcSample` carries the reasons, protected reasons, signer, signature state, risk signals, and recommendation displayed in the UI.

### StartupSecurityEngine

A read-only audit with two caches:

- **Entries (60-second cache)** — `Run`, `RunOnce` for the current user and all users (including the 32-bit view), both Startup folders, and scheduled tasks enumerated through the Task Scheduler COM API (`GetTasks(1)` includes hidden tasks). Each entry captures publisher/signature state, command, arguments, resolved shortcut target, and task actions. `StartupApproved` registry values mark disabled entries. If Task Scheduler cannot be reached, the audit still returns startup apps and reports `tasksAvailable = false` so the UI can explain the gap.
- **Health (15-second cache)** — Windows Defender status from `root\Microsoft\Windows\Defender` (`MSFT_MpComputerStatus`) and installed antivirus products from `root\SecurityCenter2` (`AntiVirusProduct`). If Defender reports enabled, it is merged with Security Center entries instead of being listed twice.

Each enabled entry is assessed with `ScoreTarget`. Multi-action tasks sum points across actions, with duplicate signals suppressed. A score of **35 or more** marks the item as needing review. Signatures are cached by path and last-write time.

### GameLibrary and GameArt

- **Steam** — finds the Steam path in the registry, reads `steamapps\libraryfolders.vdf`, scans each library's `appmanifest_*.acf`, skips runtimes/tools, and resolves the install folder.
- **Epic Games** — reads `.item` manifests from `%ProgramData%\Epic\EpicGamesLauncher\Data\Manifests` and takes the install location and launch executable.
- **Overwatch / Battle.net** — locates the install directory and uses `Overwatch Launcher.exe` / `_retail_\Overwatch.exe`.
- **Custom games** — `games.add` stores a display name, executable, and install folder in config; `games.remove` removes custom entries only.

`GameArt` extracts 128-pixel icons with `PrivateExtractIcons`, checks Steam cache artwork when available, writes PNG files under `<data dir>\art\games`, and returns `https://art.headroom.local/...` URLs. Titles, icons, and cover art are read from software already on the PC; the repository does not include game art.

Launching uses `ProcessStartInfo` with the detected executable, arguments, and working directory. Headroom does not inject code into games.

### FileScanner

`StartScan` validates the path, returns immediately, and runs the scan on a background thread. Progress is emitted through `file.scan` events in five stages:

1. **File facts and SHA-256** — streams the file with shared read access.
2. **Signature and static analysis** — Authenticode verification (`WinVerifyTrust` plus PowerShell `Get-AuthenticodeSignature` fallback for signer details), header detection (MZ/PE, ZIP, 7-Zip, PDF, images, media, scripts), PE checks, double-extension and type-mismatch checks, risk-folder checks, and script-trait checks. `StaticScore` accumulates.
3. **Windows Defender** — locates `MpCmdRun.exe` in Program Files or the Defender Platform folder and runs `-Scan -ScanType 3 -File "<path>" -DisableRemediation` with a 45-second timeout and hidden window. Exit code `0` is clean, `2` is threat, anything else is unavailable.
4. **VirusTotal reputation (optional)** — with a key, calls `GET https://www.virustotal.com/api/v3/files/<sha256>` (25-second timeout). Results are `checked`, `not_found`, `pending`, `no_key`, or `error`.
5. **Verdict and history** — `BuildResult` combines Defender, static, signature, and VirusTotal data; `RecordHistory` appends a compact entry to `config.json` (capped by the store).

**Upload path.** If VirusTotal has not seen the file and the user confirms an upload, `StartUpload` verifies scan ID, SHA-256, key, size (1 byte to 650 MiB), and file existence. A background job re-computes the hash, uploads the file, polls the analysis every 10–15 seconds, then refreshes the hash report and rebuilds the verdict. Contexts of finished scans are capped in memory.

**Key handling.** `GetApiKey()` prefers `VIRUSTOTAL_API_KEY`, then decrypts `VtKeyEncrypted` with `ProtectedData.Unprotect(..., DataProtectionScope.CurrentUser)`. Saving validates 64 hex characters and encrypts with DPAPI.

### ConfigStore

`config.json` lives in `<data dir>\config.json`, where `<data dir>` is `HEADROOM_DATA_DIR` or `%LOCALAPPDATA%\Headroom`.

- Load tries `config.json` first, then `config.json.bak`, then defaults.
- Save writes `config.json.tmp`, then atomically replaces the main file with `File.Replace` and keeps the old copy as `.bak`, with a copy fallback and up to three retries.
- Lists are normalized on load so older or partial files cannot crash the app.
- Logs go to `<data dir>\logs\headroom.log`.

Stored fields: encrypted VirusTotal key, free-goal mode (`auto` by default), hide-to-tray preference, always-keep app keys, custom games, selected game ID, active session (including parked app launch details), scan history, and activity events.

## Interface

The interface is plain HTML, CSS, and JavaScript with no framework and no build step.

| File | Responsibility |
| --- | --- |
| `js/core.js` | `HR.bridge` / `HR.api`, state container, formatters, SVG icon helper, toasts, modal and confirm dialogs. |
| `js/app.js` | Navigation, keyboard shortcuts, polling loop, window chrome actions, host commands. |
| `js/overview.js` | Memory budget, gauge, game plan, system pulse chart, needs-a-look and activity cards. |
| `js/processes.js` | Filters, search, sorting, table rendering, actions. |
| `js/drawer.js` | Process details drawer, end/keep/park/scan actions. |
| `js/startup.js` | Antivirus health, combined startup/task list, detail modal. |
| `js/scanner.js` | Scan lifecycle UI, verdict and signal rendering, upload confirmation, history. |
| `js/games.js` | Game library grid, selection, add/remove, play actions. |
| `js/settings.js` | Settings modal, key save/clear, About card. |

The SVG icon sprite is embedded in `index.html`. Fonts are bundled locally as WOFF2. `build.cmd` copies `assets/brand/dafe-mark.svg` to `dist/ui/assets/dafe-mark.svg`; the title bar, boot screen, and Settings About card load the mark from that path.

## Security properties

- No remote code, CDN assets, inline scripts, `eval`, or host objects.
- Strict CSP and blocked navigation; external links must pass the host allowlist.
- Process actions re-check PID, image name, and start time. Protected processes are refused by the engine, not only hidden in the UI.
- Parking and session operations run under an action lock, and restore checks for existence and already-running executables.
- DPAPI-encrypted API key scoped to the current Windows user.
- Upload requires a UI confirmation, and the scanned hash is re-checked before and during upload.

Threat boundaries, scoring details, and limitations are covered in [SAFETY.md](SAFETY.md) and [SECURITY.md](../SECURITY.md).
