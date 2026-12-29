# Safety model

Headroom closes apps and flags files. Both actions can affect your work if they are wrong, so the safety model is deliberately conservative. This document explains exactly what Headroom does, what it refuses to do, and where the limits are.

## Principles

1. **Act only on request.** Headroom never parks, ends, scans, or uploads anything on startup. Polling only reads data.
2. **Prefer refusal to guessing.** If a process cannot be inspected, matched to a game, or verified as an allowed optional app, it is kept.
3. **Re-check identity before acting.** Process IDs are recycled by Windows. Parking and ending verify the process ID, image name, and start time immediately before acting.
4. **Close only known optional apps.** Parking is limited to an explicit allowlist with a valid, trusted signature from the expected publisher.
5. **Explain every flag.** Suspicion scores and scan verdicts list their signals. A flag is a prompt to review, not proof of malware.
6. **Keep the user in control of the network.** No telemetry, no accounts, and no uploads without a configured key and an explicit confirmation.

## What Headroom never parks or ends

Processes are classified in this order. The earlier rules win:

1. **Active game and game files.** Processes matching the active game, any known game, or any file inside a detected game install folder are protected. This includes overlays and helpers.
2. **Core Windows processes and security products.** Examples include `System`, `Registry`, `smss`, `csrss`, `wininit`, `winlogon`, `services`, `lsass`, `svchost`, `dwm`, `explorer`, Defender services, and third-party antivirus/EDR services. Names alone are not enough: many core names must run from a believable system location to receive protection; the same name running from a user folder is treated as suspicious instead.
3. **Game launchers, stores, overlays, and anti-cheat.** Steam, Epic, Battle.net, Riot/Vanguard, EA, Ubisoft, Rockstar, Easy Anti-Cheat, BattlEye, FACEIT, Overwolf, and similar software stay running so games start and anti-cheat stays intact.
4. **Display, audio, input, and vendor helpers.** GPU, audio, keyboard/mouse, and laptop vendor utilities are kept to avoid stutter, lost sound, or broken controls.
5. **Headroom and WebView2.** The app itself and the shared WebView2 runtime are never candidates.
6. **Processes Headroom cannot inspect.** If Headroom cannot fully inspect a process, it marks it protected and keeps it.

These lists live in `src/Headroom/Catalog.cs`. They are intentionally conservative and may miss niche software; missing software falls into a non-parkable category, so the failure mode is "Headroom leaves it alone", not "Headroom closes it".

## What counts as an optional app

An app can be parked only when **both** conditions hold:

- Its image name (lowercase) is on the fixed optional allowlist in `Catalog.cs`. The list covers common browsers (Chrome, Edge, Firefox, Brave, Opera, Vivaldi), chat and call apps (Discord, Slack, Teams, Skype, Zoom, Telegram, WhatsApp, Signal), music (Spotify), cloud sync (OneDrive, Dropbox, Google Drive), and Adobe desktop helpers (Creative Cloud, Acrobat, CoreSync, and related processes).
- Windows verifies a valid Authenticode signature on the executable and the signer matches the expected publisher keyword for that allowlist entry.

If either check fails, the process is not parkable. Marking an optional app **Always keep** prevents Headroom from recommending or parking it even when it is on the allowlist.

Open apps that are not on the allowlist — a game, a code editor, a terminal, an unknown utility — are never parked automatically. You can still end a non-protected process from the Processes page after reviewing its details.

## Parking and restore

### Before parking

- Headroom recomputes a fresh engine scan and considers only plan groups whose app key you selected. A maximum of 20 apps can be parked in one direct park request.
- For each process in a group, Headroom opens the process by PID and confirms the image name and, when known, that the start time matches within two seconds.
- If any check fails, that process is skipped. A process that has already exited is ignored.

### How a parked app is closed

- Headroom calls `Process.Kill()` on each verified process and waits up to 1.5 seconds for exit.
- **Parking is a close, not a save.** Apps are terminated rather than asked to close politely. Unsaved work in a parked app can be lost. Save documents before parking. Headroom's UI describes parking as closing apps; this policy makes the behavior explicit.
- After the group is processed, Headroom counts remaining processes with the same image name. If some are still running, the session records a warning; restore will skip that app while it remains open.
- For each app that had at least one process closed, Headroom saves the app name, executable path, original command-line arguments, working folder, closed process count, and observed memory.

### Session state

- A session is stored in `config.json` together with the game, start time, freed bytes, and parked apps.
- Headroom allows one active session at a time. Restore or end it before starting another.
- Config writes are atomic with a `.bak` backup. If saving fails after apps were closed, Headroom reports a save error and asks you to keep the window open and restore from the session card.
- The session survives closing Headroom, hiding to the tray, and restarting Windows. It survives a crash as long as the config file was already written.
- Headroom does not auto-restore on startup. Use the Overview session card or the tray menu's **Restore parked apps and open**.

### Restore behavior

- Restore starts each unique saved executable once. If the app is already running, it is skipped rather than duplicated.
- Missing executable paths are reported as failures; nothing is downloaded or reinstalled.
- Headroom tries the saved arguments and working folder first. If that start fails and arguments were present, it retries once with no arguments.
- The session is cleared after the restore attempt, and the activity log records restored, skipped, and failed counts.
- Restore reopens the program, not its previous internal state. Tabs, unsaved documents, and login sessions depend on the app.

### Ending a process from Processes

- The request includes PID, image name, and start time. Headroom re-scans and compares them before ending, and refuses protected processes and PID 4/System.
- Ending a process is immediate and is not added to a restore session.

## Suspicion scoring for processes

Processes that are not matched by the earlier rules receive a risk score capped at 100. A score of **35 or more** marks the process as **Needs review**. Signals are shown in the process drawer.

| Signal | Points |
| --- | ---: |
| Digital signature present but invalid | +40 |
| Unsigned program in a temporary or shared folder | +25 |
| Unsigned program in a Downloads folder | +18 |
| Unsigned program in another user-writable folder | +8 |
| Uses a core Windows process name from outside the system folders | +65 |
| Uses a protected system/security process name from an unsafe location | +40 |
| Windows scripting tool starting from an unusual folder (unless validly Microsoft-signed) | +40 |
| Command line contains hidden or encoded command patterns | +35 |
| Command line uses Windows tools to download or run hidden code | +30 |
| Starts with Windows and is unsigned | +15 |

A process that is simply an open, unknown app or a signed background service is not flagged. A flagged process can be ended manually (`CanEnd`), but it is never parkable. Scan it before deleting or ending it when you do not recognize it. A heuristic score is not a malware verdict.

## Startup & security audit

The audit is **read-only**. Headroom never enables, disables, or deletes startup items or scheduled tasks. Use Windows Settings → Apps → Startup or Task Scheduler to make changes.

### Sources

- `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` and `RunOnce`
- `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Run` and `RunOnce`, plus the 32-bit `WOW6432Node` views
- Current-user and all-users Startup folders (including shortcut resolution)
- Task Scheduler via COM, including hidden tasks, task actions, triggers, and state
- `StartupApproved` keys to detect items disabled in Windows

Disabled entries and entries with no active triggers are shown as disabled and are not scored. Entries whose target file is missing are labeled "File missing" and are not scored.

### Representative signals

The startup scorer evaluates every action of a task and sums points, with duplicate signals suppressed:

- Invalid signature: +40; unsigned in a temporary/shared folder: +25; unsigned in Downloads: +18; unsigned elsewhere user-writable: +8; unsigned startup item: +15
- Core Windows process name outside system folders: +65
- Windows script host or scripting tool starting from an unusual folder: +40
- Script file (`.cmd`, `.bat`, `.ps1`, `.vbs`, `.js`, `.wsf`, `.hta`) outside system folders: +25
- Hidden non-Microsoft task with an unsigned file: +10
- Hidden or encoded command line: +35
- Living-off-the-land download/execute command line: +30
- Script interpreters (`powershell`, `pwsh`, `cmd`, `wscript`, `cscript`, `mshta`) are also inspected for referenced script paths, which are scored individually.

A total of **35 or more** marks the item **Needs review**. The details dialog shows the exact signals, signer, command, and source. Use **Scan file** to send the executable to the File Scanner or **Open folder** to inspect it in Explorer.

### Antivirus health

- **Windows Defender** is read from WMI: `RealTimeProtectionEnabled`, `AntivirusEnabled`, signature age and version, running mode, and `IsTamperProtected`.
- Definitions up to 3 days old are treated as up to date in the UI.
- **Security Center** products are read from `root\SecurityCenter2` (`AntiVirusProduct`). If Defender reports enabled, the UI uses Defender's live status for the Defender tile and keeps other registered products separate.
- Task Scheduler data is cached for 60 seconds and health data for 15 seconds. **Refresh** forces both.
- If Task Scheduler is blocked, the page keeps working with startup apps and displays a notice that scheduled tasks could not be read.

## Profiles, graphics, and temp cleaner

- **Profiles only change your own Windows settings.** Standard, Gaming, and Developing adjust the memory goal percentage and which optional apps may be parked. Gaming additionally sets the selected game's per-app GPU preference, turns on Windows Game Mode, raises the launched game's process priority while it runs, and cleans temp files older than 1 hour before play. Switching back to Standard or Developing undoes only the GPU preference values and Game Mode change that the Gaming profile itself made (recorded in `config.json`); GPU preferences you set yourself in Windows are kept.
- **GPU preference.** Headroom writes `HKCU\Software\Microsoft\DirectX\UserGpuPreferences` for the selected game's executable only (`GpuPreference=2;`, preserving other values on the same entry). This is the same per-app setting as Windows Settings > System > Display > Graphics. Turning the switch off removes only that GPU preference.
- **No merging of GPUs.** Two different graphics adapters (for example NVIDIA RTX and AMD Radeon) cannot be combined into one faster adapter. Headroom shows both, picks the dedicated card as the game GPU, and asks Windows to use it for your game. The integrated card keeps handling light desktop work.
- **Game Mode.** `HKCU\Software\Microsoft\GameBar\AutoGameModeEnabled` set to `1`. A missing value is reported as on, which matches the Windows default.
- **Temp cleaner scope.** Only three folders are scanned or cleaned: your user temp folder, the Windows temp folder, and `%LOCALAPPDATA%\CrashDumps`. Only files older than the active profile's age limit are deleted. Reparse points (junctions and symlinks) are never followed, read-only files and files in use are skipped, and only empty folders inside those roots are removed. Nothing else on the PC is touched, and no files are moved to the Recycle Bin (so freed space is immediate and files cannot be restored from there).
- **Optimize now and pre-launch cleanup.** These run the same scoped rules. Optimize now applies the profile and cleanup on a background worker thread and reports the result when it finishes. The pre-launch cleanup is silent, time-budgeted (3.5 seconds), runs on a worker thread while the game starts, and only runs when the profile enables it. The game priority boost is also applied on a worker thread.

## In-game overlay

- **When it shows.** Only when **In-game overlay** is enabled (on by default), a session was started from Headroom with a launch request, and the game's process is running. It hides after three missed samples when the game exits and immediately when the session ends.
- **Click-through and never takes focus.** The panel is a layered tool window with `WS_EX_TRANSPARENT`, `WS_EX_LAYERED`, `WS_EX_TOOLWINDOW`, and `WS_EX_NOACTIVATE`. Mouse clicks pass through to the game or desktop below it, it does not appear in the taskbar or Alt+Tab, and it never activates.
- **Read-only, local readings.** RAM comes from `GlobalMemoryStatusEx`, CPU from system idle/kernel/user times, and VRAM from the "GPU Adapter Memory" performance counters (`Dedicated Usage`) of the adapter whose LUID matches the game GPU (resolved through DXGI by name and VRAM), shown against that GPU's total VRAM. If the adapter cannot be matched, all adapter instances are summed instead. No counters are read while the overlay is off or no launched session is active. Nothing is written, captured, or sent over the network, and Headroom does not inject code into the game.
- **Topmost, not guaranteed over exclusive fullscreen.** The panel is topmost, so it stays visible over windowed and borderless games. A game that takes exclusive fullscreen control of the display can cover it. If the GPU driver does not publish the "GPU Adapter Memory" counters, VRAM shows `—` while RAM and CPU keep working.

## File Scanner

### Stages and limits

1. **SHA-256** of the file bytes, streamed with read sharing.
2. **Signature and static checks.** Authenticode state (valid, invalid, signed but untrusted, missing), signer, company, version, header-based file type, PE header checks, double extensions, executable disguised as a document or other type, unsigned files in risky folders, broken signatures, and script traits. These add to a static score.
3. **Windows Defender on-demand scan** with `-Scan -ScanType 3 -File "<path>" -DisableRemediation` and a 45-second timeout. `-DisableRemediation` means Defender reports a threat but does not quarantine, delete, or change the file. Exit code 0 = clean, 2 = threat, other = unavailable. Defender can be unavailable if disabled or managed by another antivirus.
4. **Xvirus on-demand scan** when enabled in Settings. On first use, Headroom downloads the official Xvirus CLI release from GitHub, verifies its pinned SHA-256 digest, extracts it to `%LOCALAPPDATA%\Headroom\xvirus`, and updates its signatures (network: GitHub and `cloud.xvirus.net`). The engine then scans the file locally with its cloud scan option disabled. It never runs in the background. If it is disabled, missing, or errors, the scan continues and the Xvirus card explains what happened.
5. **VirusTotal hash lookup** when a key is configured. Headroom sends only the SHA-256 hash to `GET /api/v3/files/<sha256>`. If the file is not known, the cloud status is "Not seen before" and no file content was sent.
6. **Verdict.** See the precedence below.

The scanner does not unpack archives, emulate code, disassemble programs, or run the file. ZIP/Office/7-Zip files are hashed, checked by signature and header, and scanned by Defender and Xvirus as a whole file.

### Verdict precedence

| Verdict | Rule |
| --- | --- |
| **Malicious** | Defender or Xvirus reported a threat, **or** VirusTotal report has at least 3 malicious engines. |
| **Suspicious** | VirusTotal has at least 1 malicious or suspicious engine (but fewer than 3 malicious), **or** Xvirus flagged the file as suspicious, **or** static score is 35 or more. |
| **Clean** | VirusTotal report was retrieved, no local engine flagged a threat, and the verdict was not Malicious or Suspicious. |
| **Looks safe** | No VirusTotal report, Defender is clean, Xvirus is clean or not used, the signature is valid and trusted, and the static score is below 20. |
| **Unverified** | Everything else: incomplete checks, unsigned files without cloud data, Defender unavailable, cloud errors, or pending analysis. |

Verdict labels in the UI: Clean, Looks safe, Unverified, Suspicious, Malicious. Each result includes a plain-language summary and advice. "Clean" from VirusTotal reflects engine results at that moment, not a guarantee that a file is harmless.

### VirusTotal upload rules

- Uploads require a saved or environment-provided API key and a hash that VirusTotal has not seen.
- The UI asks for explicit confirmation and warns that uploaded files are shared with security companies and researchers.
- Headroom sends only the selected file, not system data, scan history, or settings.
- Size limit: greater than 0 bytes and at most 650 MiB.
- Before upload, Headroom re-computes SHA-256 and refuses if the file changed since the scan. The UI also passes the originally scanned hash for verification.
- After upload, Headroom polls the analysis (10, 15, and 15 seconds) and refreshes the hash report, then rebuilds the verdict and history entry.
- Free VirusTotal API limits may cause HTTP 429 errors; Headroom shows a clear message and does not retry in a loop.
- Public API uploads can become publicly downloadable by VirusTotal. Never upload private documents, passwords, keys, or personal data.

### API key storage

- Saved keys are validated as 64 hexadecimal characters and encrypted with Windows DPAPI (`DataProtectionScope.CurrentUser`). Only the last four characters are shown in Settings.
- The key is stored in `config.json` as ciphertext; another Windows user cannot decrypt it. Malware running as your own account can, because DPAPI is tied to your account.
- `VIRUSTOTAL_API_KEY` overrides the saved key when present. Use it only for development; environment values are not DPAPI-protected.
- Clearing the key removes the encrypted value from config. Scan history remains.

## Data and privacy

| Location | Data |
| --- | --- |
| `%LOCALAPPDATA%\Headroom\config.json` (+ `.bak`) | Settings, keep list, custom games, active session, scan history, activity, encrypted key. |
| `%LOCALAPPDATA%\Headroom\logs\headroom.log` | Local error and diagnostic messages. May include file paths. |
| `%LOCALAPPDATA%\Headroom\WebView2\` | Browser profile/cache for the Microsoft WebView2 control. |
| `%LOCALAPPDATA%\Headroom\art\games\` | Extracted game icons and cover art. |
| `%LOCALAPPDATA%\Headroom\xvirus\` | On-demand Xvirus engine and signatures (about 190 MB), created on the first scan; removable in Settings. |

- Headroom's application code includes no analytics, telemetry, crash reporting, or auto-update. Its only network calls are: `www.virustotal.com` when a key is configured, and — on the first scan with Xvirus enabled — the Xvirus GitHub release download and the engine's signature update (`cloud.xvirus.net`). Xvirus cloud scanning is turned off in the engine settings.
- The embedded WebView2 Runtime and Windows Defender are Microsoft components with their own behavior and policies.
- Links opened in your default browser are limited to the external-link allowlist.
- Deleting `%LOCALAPPDATA%\Headroom` resets the app. If a session is active, restore parked apps first or reopen them yourself.

## Known limits

- **Not a real-time antivirus.** Headroom does not install a filter driver, scan on file access, block execution, or replace Windows Security. It uses Defender's command-line scanner, the on-demand Xvirus engine, and optional VirusTotal reputation. Xvirus is not run in the background, and both engines can miss new or targeted threats.
- **Two GPUs cannot be merged.** Windows uses a hybrid pair together (the dedicated card renders games, the integrated card handles light work), but it cannot pool two different cards into one faster card. Headroom sets the per-app preference and Game Mode; real frame-rate gains depend on the game and drivers.
- **Temp cleaning is permanent.** Files deleted by the temp cleaner skip the Recycle Bin. Only old files in the three temp roots are removed, but anything stored there intentionally (for example old crash dumps needed for troubleshooting) will be gone. Changing the profile changes the age limit.
- **Xvirus engine download needs internet once.** The first Xvirus scan requires the GitHub download (about 80 MB) and signature update (about 90 MB). Offline first scans report Xvirus as unavailable and still finish with Defender, signature, and static checks.
- **The overlay can be covered by exclusive fullscreen.** It is topmost over windowed and borderless games, but direct fullscreen display modes can hide it. VRAM also depends on the GPU driver publishing the "GPU Adapter Memory" performance counters.
- **Heuristics can be wrong in both directions.** Signed malware and novel threats can score low; legitimate custom tools can score high. Always review signals.
- **Allowlist coverage is small.** Many legitimate apps are not parkable. This is intentional; add new optional apps carefully with signature checks in `Catalog.cs`.
- **Memory estimates are approximate.** The plan sums the private memory of matched processes. Actual free memory after parking depends on Windows caching, pagefile activity, and shared memory, so the "freed" value is an estimate.
- **Force-close semantics.** Parking terminates processes; apps with background sync, updaters, or crash recovery may behave differently on restore. Save work first.
- **Windows only.** Startup, Defender, WinVerifyTrust, and signature logic rely on Windows APIs.
- **Unsigned builds.** Release binaries built from source are not code-signed, so Windows SmartScreen may show a warning until the project has a signing certificate.
- **Task Scheduler and WMI access can be restricted.** Non-admin users can read most data, but policy, corruption, or another AV product can hide or override some results. The UI reports those gaps instead of inventing values.
