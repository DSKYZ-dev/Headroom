# Credits and third-party projects

Headroom 1.0.0 is designed and built by **DAFE Productions**. This page records every third-party component that ships with the app, every external service it can use, and the open-source security projects that were reviewed during design without being bundled.

## Bundled components

### Microsoft Edge WebView2 SDK 1.0.4443.33

- **Vendor:** Microsoft Corporation
- **Project:** https://learn.microsoft.com/microsoft-edge/webview2/
- **Package:** `Microsoft.Web.WebView2` (NuGet)
- **Files shipped in this repository:** `vendor/webview2/Microsoft.Web.WebView2.Core.dll`, `Microsoft.Web.WebView2.WinForms.dll`, `WebView2Loader.dll`, plus the package's `LICENSE.txt`, `NOTICE.txt`, and `.nuspec`.
- **Files copied to builds:** the three DLLs go to `dist\`; license and notice go to `dist\licenses\WebView2-LICENSE.txt` and `dist\licenses\WebView2-NOTICE.txt`.
- **License:** Microsoft's WebView2 SDK license, a BSD-3-Clause-style license (`LICENSE.txt`), plus third-party notices in `NOTICE.txt`. The full texts are reproduced in [THIRD_PARTY_NOTICES.md](../THIRD_PARTY_NOTICES.md).
- **Use in Headroom:** hosts the local HTML/CSS/JS interface inside the native window and handles messages between the interface and C#.
- **Runtime note:** the Evergreen WebView2 Runtime is a separate Microsoft component installed with Windows or by the user. Headroom does not redistribute the runtime.

### Fonts

| Font | Copyright | Source | License | Files |
| --- | --- | --- | --- | --- |
| **Manrope** | Copyright 2018 The Manrope Project Authors (https://github.com/googlefonts/manrope) | https://github.com/googlefonts/manrope | SIL Open Font License 1.1 | `ui/fonts/manrope.woff2`, `ui/fonts/OFL-Manrope.txt` |
| **JetBrains Mono** | Copyright 2020 The JetBrains Mono Project Authors (https://github.com/JetBrains/JetBrainsMono) | https://github.com/JetBrains/JetBrainsMono | SIL Open Font License 1.1 | `ui/fonts/jetbrains-mono.woff2`, `ui/fonts/OFL-JetBrainsMono.txt` |

Both fonts are bundled locally as WOFF2 files so the interface works offline. The OFL requires the copyright notice and license text to travel with the fonts; the license files are included in `ui/fonts/` and copied with the interface to `dist/ui/fonts/`.

### Original artwork

- **Headroom app icon** (`assets/headroom.ico`): drawn for Headroom.
- **DAFE Productions brand** (`assets/brand/dafe-mark.svg`, `dafe-mark.png`, `dafe-lockup.svg`, `dafe-lockup.png`): created for DAFE Productions and used in the title bar, boot splash, Settings About card, tray tooltip, README, and repository social preview. `build.cmd` copies `assets/brand/dafe-mark.svg` to `dist/ui/assets/dafe-mark.svg` for the app. Usage notes are in [`assets/brand/README.md`](../assets/brand/README.md); the lockup uses a light wordmark and is intended for dark backgrounds.
- **Interface icons**: inline SVG paths maintained in `ui/index.html` as part of Headroom's source.
- **Screenshots and hero banner** (`docs/media/`): captured from Headroom 1.0.0 with a clean test profile. The hero banner composes the Overview screenshot with the DAFE Productions lockup and Manrope/JetBrains Mono typography.

## External services

### VirusTotal API v3

- **Service:** https://www.virustotal.com/ (Google / VirusTotal)
- **Use:** optional file reputation checks. The user supplies their own API key in Settings or through `VIRUSTOTAL_API_KEY`.
- **Data sent:** only the SHA-256 hash for lookups (`GET /api/v3/files/<sha256>`). File content is uploaded (`POST /api/v3/files`) only after the user confirms an upload in the UI, and only when VirusTotal has not seen the hash before.
- **Terms:** use is governed by VirusTotal's terms of service and API quotas. Uploaded files may be shared with security companies and researchers. Headroom is not affiliated with or endorsed by VirusTotal or Google.
- **No key:** Headroom skips VirusTotal entirely.

Game names, logos, and cover art shown inside the app belong to their respective publishers. Headroom extracts art from games already installed on the user's PC and does not distribute game assets. Screenshots in this repository show Overwatch cover art from a local Battle.net installation; Overwatch is a trademark of Blizzard Entertainment.

## Evaluated antivirus projects (not bundled)

The File Scanner was designed after reviewing four open-source security projects. **None of their source code, binaries, signatures, models, or assets are included in Headroom 1.0.0.** Windows Defender remains the local scanning engine. These projects are credited here as reference work and as candidates for future opt-in engines.

| Project | License | Stack | What Headroom's design review took from it | Status in 1.0.0 |
| --- | --- | --- | --- | --- |
| [Xvirus](https://github.com/danisss9/Xvirus) | MIT | .NET 8, C# SDK and Native AOT SDK | Scanning engine pipeline, signatures, heuristics, YARA translation, optional AI models. The best future fit for a .NET second-opinion engine behind an explicit scan action. | Not bundled. |
| [ClamAV](https://github.com/Cisco-Talos/clamav) | GPL-2.0 | C/C++, cross-platform engine and daemon | Mature open-source engine design and signature format. A proven second-opinion option, with GPL obligations to consider before linking or bundling. | Not bundled. |
| [Rempart](https://github.com/Mitras310/Rempart) | GPL-3.0 | .NET 10, WPF UI, Windows service | Real-time monitoring ideas: ETW, AMSI script checks, and a YARA interpreter. Useful as a reference for a future behavior monitor. Very new preview project. | Not bundled. |
| [Sentinel](https://github.com/psihijatrija/Sentinel) | MIT | .NET Framework 4.8 | User-mode EDR design using ETW telemetry, behavior rules, and attack mapping. Reviewed only as a learning reference; its automatic process-tree termination was judged too risky for a memory-cleaning app. | Not bundled. |

Notes:

- Licenses and project details were checked in December 2026. Upstream projects can change their code and license terms; verify them again before integrating anything.
- Xvirus, ClamAV, Rempart, and Sentinel are trademarks or names of their respective authors. Headroom is not affiliated with or endorsed by any of them.
- Headroom's scanner code in `src/Headroom/FileScanner.cs` is original DAFE Productions code built on Microsoft Defender, Authenticode, and the VirusTotal API.

## Development tools mentioned in documentation

These are not shipped with Headroom:

- **Playwright** (`playwright-core`) was used during release testing to drive the local WebView2 interface and capture screenshots. Playwright is licensed under Apache-2.0.
- **GitHub Actions** (`actions/checkout`, `actions/upload-artifact`) runs the optional CI workflow; those actions are licensed by GitHub under their own terms.

## License summary

| Component | License | Where the full text lives |
| --- | --- | --- |
| Headroom | MIT © 2026 DAFE Productions | [LICENSE](../LICENSE) |
| Microsoft WebView2 SDK | Microsoft WebView2 license + third-party notices | [vendor/webview2/LICENSE.txt](../vendor/webview2/LICENSE.txt), [vendor/webview2/NOTICE.txt](../vendor/webview2/NOTICE.txt), [THIRD_PARTY_NOTICES.md](../THIRD_PARTY_NOTICES.md) |
| Manrope | SIL OFL 1.1 | [ui/fonts/OFL-Manrope.txt](../ui/fonts/OFL-Manrope.txt) |
| JetBrains Mono | SIL OFL 1.1 | [ui/fonts/OFL-JetBrainsMono.txt](../ui/fonts/OFL-JetBrainsMono.txt) |
| Xvirus, ClamAV, Rempart, Sentinel | Not shipped | Upstream repositories |

For consolidated license text, see [THIRD_PARTY_NOTICES.md](../THIRD_PARTY_NOTICES.md).
