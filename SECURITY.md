# Security Policy

## Supported versions

| Version | Supported |
| --- | --- |
| 1.0.x | Yes |
| `main` branch (unreleased changes) | Best effort |
| Older builds | No |

## Reporting a vulnerability

Please report security issues **privately**. Do not open a public issue for a vulnerability.

1. Use GitHub's private vulnerability reporting on this repository: **Security → Advisories → Report a vulnerability**.
2. If private reporting is not enabled, contact the repository owner through their GitHub profile and ask for a private channel before sharing details.
3. Include the Headroom version, Windows version, clear reproduction steps, impact, and any proof-of-concept files or logs. Remove personal paths, host names, and API keys.

You can expect an initial reply within a few days. This is a personal project by DAFE Productions, so fixes are best effort and there is no paid bug bounty.

## In scope

- The C# host in `src/Headroom/`, including the WebView2 message bridge, virtual host mapping, navigation and external-link allowlist.
- The local interface in `ui/` and the `build.cmd` build process.
- Parking, process-ending, and restore logic, including identity checks and protection rules.
- File Scanner parsing, Authenticode inspection, Defender command handling, and VirusTotal upload logic.
- Storage of the VirusTotal API key with Windows DPAPI and protection of local configuration data.
- Repository supply-chain issues such as malicious changes in vendored files (`vendor/webview2/`, `ui/fonts/`) or the CI workflow.

## Out of scope

- Vulnerabilities in Windows Defender, Microsoft Edge WebView2, VirusTotal, or other third-party services. Report those to the vendor.
- The need to click through Windows SmartScreen warnings on an unsigned community build.
- Attacks that already require administrator rights, code execution as the same user, physical access, or a compromised Windows account. DPAPI protects the stored key from other users on the same PC, not from malware running as you.
- Social engineering, denial of service on your own machine by ending processes you chose to end, or false positives/negatives in heuristic scoring. Heuristic flags are not verdicts; report repeatable logic errors as regular bugs.
- Game anti-cheat behavior, bans, or game launch failures caused by third-party software.

## Security design notes

- Headroom runs with `asInvoker`; it does not request administrator rights.
- The interface loads from `https://headroom.local` mapped to the local `ui` folder. Host objects are disabled, top-level navigation away from that origin is canceled, and new windows are blocked.
- Only approved `https://` links on a short allowlist can open in the system browser.
- DevTools and browser accelerator keys are disabled unless the `HEADROOM_DEBUG_PORT` environment variable is set for local development.
- Parking and process-ending re-check the process ID, image name, and start time immediately before acting. Protected processes are refused even if a request is sent directly over the message bridge.
- VirusTotal lookups happen only when a key is configured. File content is uploaded only after an explicit confirmation in the UI; the SHA-256 is re-computed before upload.
- VirusTotal uploads are shared with security companies and researchers. The UI warns you before an upload.

## Hardening tips

- Keep Windows and Microsoft Edge WebView2 Runtime up to date.
- Use a VirusTotal API key with the smallest scope you need, and clear it in Settings if you stop using cloud checks.
- Download builds only from the official repository or build them yourself from source.
- To inspect behavior offline, leave Settings → VirusTotal cloud checks off. Headroom then makes no outbound requests to VirusTotal.
