# Build guide

Headroom builds with tools that ship with Windows. There is no package restore and no JavaScript build step.

## Requirements

- Windows 10 or Windows 11, 64-bit
- .NET Framework 4.x compiler at `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe` (included with Windows)
- Microsoft Edge WebView2 Runtime to run the app
- PowerShell 5.1 or later for `scripts\create-shortcut.ps1`
- Git (optional, for cloning and contributing)

The WebView2 SDK DLLs are already vendored in `vendor\webview2\` (version 1.0.4443.33), along with `LICENSE.txt`, `NOTICE.txt`, and the NuGet `.nuspec`. The on-demand Xvirus engine is not bundled; the File Scanner downloads it into the data folder on the first scan. Its MIT license text is in `vendor\xvirus\LICENSE.txt`.

## Build

From the repository root:

```bat
build.cmd
```

The script:

1. Checks for `csc.exe` and the vendored WebView2 DLLs.
2. Creates `dist\` and copies the three WebView2 SDK files:
   - `Microsoft.Web.WebView2.Core.dll`
   - `Microsoft.Web.WebView2.WinForms.dll`
   - `WebView2Loader.dll`
3. Compiles `src\Headroom\*.cs` into `dist\Headroom.exe` as a 64-bit Winexe with optimization enabled, UTF-8 source handling, the app manifest, and the embedded application icon. The compile references include `System.IO.Compression.dll` for unpacking the Xvirus engine release.
4. Replaces `dist\ui\` with a fresh copy of `ui\` and copies `assets\brand\dafe-mark.svg` to `dist\ui\assets\dafe-mark.svg` (the single source of the in-app mark).
5. Copies `LICENSE` and `THIRD_PARTY_NOTICES.md` into `dist\`, and WebView2 license/notice files plus `vendor\xvirus\LICENSE.txt` (`Xvirus-LICENSE.txt`) into `dist\licenses\`.

A successful build prints:

```text
BUILD OK - dist\Headroom.exe
```

`dist\` is excluded from Git.

### Output layout

```text
dist/
├─ Headroom.exe
├─ Microsoft.Web.WebView2.Core.dll
├─ Microsoft.Web.WebView2.WinForms.dll
├─ WebView2Loader.dll
├─ LICENSE
├─ THIRD_PARTY_NOTICES.md
├─ licenses/
│  ├─ WebView2-LICENSE.txt
│  ├─ WebView2-NOTICE.txt
│  └─ Xvirus-LICENSE.txt
└─ ui/
   ├─ index.html
   ├─ assets/dafe-mark.svg
   ├─ css/...
   ├─ js/...
   └─ fonts/...
```

Keep `ui\`, the DLLs, and `Headroom.exe` together when copying the build.

## Run

```bat
dist\Headroom.exe
```

On first run Headroom creates `%LOCALAPPDATA%\Headroom\`. Closing the window exits the app and keeps parked sessions saved. With **Hide Headroom to the tray** enabled (default), Headroom hides to the tray when your game starts; click the tray icon to bring it back.

### Desktop shortcut

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\create-shortcut.ps1
```

The script writes `Headroom.lnk` on the current user's Desktop with:

- Target: `<repo>\dist\Headroom.exe`
- Working folder: `<repo>\dist`
- Icon: `Headroom.exe,0`

Run it again after moving the repository or rebuilding.

## Development

### Use a separate profile

Never test against your live `%LOCALAPPDATA%\Headroom` profile. Point Headroom at a temporary folder:

```bat
set HEADROOM_DATA_DIR=C:\Temp\Headroom-Dev
dist\Headroom.exe
```

Or in PowerShell:

```powershell
$env:HEADROOM_DATA_DIR = Join-Path $env:TEMP 'Headroom-Dev'
.\dist\Headroom.exe
```

Copy your existing profile into that folder only when you need realistic data, and remember screenshots may contain your host name and paths.

### Environment variables

| Variable | Effect |
| --- | --- |
| `HEADROOM_DATA_DIR` | Overrides the data folder (`config.json`, logs, WebView2 profile, extracted art). |
| `HEADROOM_UI_DIR` | Loads the interface from another folder instead of `ui\` beside the executable. Useful for live UI work with a single HTML/CSS/JS edit and restart. If you point it at the repo's `ui\` folder, copy `assets\brand\dafe-mark.svg` to `ui\assets\dafe-mark.svg` once so the DAFE mark resolves (`build.cmd` does this automatically for `dist\ui\`). |
| `HEADROOM_DEBUG_PORT` | Starts WebView2 with `--remote-debugging-port=<value>` and enables DevTools, context menus, and browser accelerator keys. Local development only. |
| `VIRUSTOTAL_API_KEY` | Supplies a VirusTotal key for testing cloud checks. Takes priority over the saved key and is not DPAPI-encrypted. Never commit it. |

### Remote debugging the interface

```powershell
$env:HEADROOM_DATA_DIR = Join-Path $env:TEMP 'Headroom-Dev'
$env:HEADROOM_DEBUG_PORT = '9333'
.\dist\Headroom.exe
```

Then either open `http://127.0.0.1:9333` in a Chromium browser for DevTools, or connect with Playwright:

```js
const { chromium } = require('playwright-core');
const browser = await chromium.connectOverCDP('http://127.0.0.1:9333');
const page = browser.contexts()[0].pages()[0];
await page.evaluate(() => HR.state.snapshot);
```

The UI exposes `HR.navigate(pageId)`, `HR.state`, `HR.api(method, params)`, and `HR.startFileScan(path)` for scripted checks. Debug mode leaves host-object restrictions in place.

Close the test instance gracefully (`HR.api('window.close', {})`) instead of killing unrelated processes.

### Useful checks

```bat
for %f in (ui\js\*.js) do @node --check "%f"
```

Run a clean build after changing C#, manifests, or `build.cmd`. After changing only `ui\`, rebuild or use `HEADROOM_UI_DIR` to serve the working copy.

Manual smoke checklist for UI work:

- Overview loads with memory budget, game plan, and system pulse.
- Performance shows detected hardware and profiles; Temp scan, Clean, and Optimize now keep the window responsive while they work.
- Settings shows the In-game overlay toggle; the tray menu has an In-game overlay checkable item.
- Processes filter tabs and search work; a detail drawer opens.
- Startup & security shows Defender health and entries; Refresh completes.
- File Scanner completes a scan of a known-safe file.
- Settings opens, shows the DAFE logo in About, and saves no invalid key.
- No console errors; polling pauses when hidden to tray.

## Continuous integration

`.github/workflows/build.yml` runs on pushes to `main`, pull requests, and manual dispatch. It uses `windows-latest` to run `build.cmd`, checks required output files, and uploads `dist/` as the `Headroom-win-x64` artifact. It does not publish releases.

## Updating WebView2

1. Download the `Microsoft.Web.WebView2` NuGet package (`.nupkg` is a ZIP).
2. Replace `Microsoft.Web.WebView2.Core.dll`, `Microsoft.Web.WebView2.WinForms.dll`, and `WebView2Loader.dll` in `vendor\webview2\` with the versions built for `.NET Framework` / WinForms x64.
3. Replace `LICENSE.txt`, `NOTICE.txt`, and `Microsoft.Web.WebView2.nuspec` from the same package.
4. Update the version in `docs/CREDITS.md`, `THIRD_PARTY_NOTICES.md` (if the license or notice changed), and this guide.
5. Run `build.cmd` and smoke-test the interface.

The Evergreen WebView2 Runtime installed on the PC is what actually renders the UI; the SDK DLLs only provide the host control and loader.

## Releasing a new version

1. Update the version in:
   - `src/Headroom/app.manifest` (`assemblyIdentity version`)
   - `README.md`, `docs/ARCHITECTURE.md`, and any docs that name the current version (the in-app interface shows no version numbers)
2. Add a dated entry to `CHANGELOG.md`.
3. Run `build.cmd` and verify `dist\Headroom.exe` and its license files.
4. Run the smoke checklist with a fresh `HEADROOM_DATA_DIR`.
5. Update the shortcut with `scripts\create-shortcut.ps1`.
6. Commit the source and docs only. Confirm `git status` does not include `dist/`, agent notes, temp profiles, or keys.
7. Tag the release (`vX.Y.Z`) and attach a ZIP of `dist/` to the GitHub release if desired. Release binaries are unsigned unless a code-signing certificate is configured.

## Troubleshooting

| Symptom | Cause and fix |
| --- | --- |
| `Could not find the .NET Framework 4.x compiler` | Run `build.cmd` on Windows with .NET Framework 4.x installed. Check `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`. |
| `Headroom could not find its interface folder` | `ui\` is missing beside `Headroom.exe`. Rebuild or set `HEADROOM_UI_DIR`. |
| `Headroom could not start its interface` | Install or repair the Microsoft Edge WebView2 Runtime; see `logs\headroom.log` in the data folder. |
| "Headroom is already running" message | Another instance owns the single-instance mutex. Look in the tray; exit the existing instance first. |
| Blank or stale screenshots | Hard-reload by restarting the app; if using `HEADROOM_UI_DIR`, confirm the path. |
| VirusTotal returns 401/403/429 | Wrong or restricted key, or free-tier rate limit. Correct the key in Settings or wait and retry. |
| Defender "Not available" in scan results | Defender is disabled, another AV product controls it, or `MpCmdRun.exe` is blocked. The scanner still reports signature and cloud data. |
| Build fails after moving folders | Run `build.cmd` from the repository root; it changes to its own folder (`%~dp0`) automatically. |
