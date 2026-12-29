# Requirements, safety and limits

What to check before you install.

## Runtime & System Requirements

### Minimum Requirements (GUI / CLI)

| Item | Requirement |
|---|---|
| OS | Windows 10 1809 (Build 17763) or later |
| Architecture | x64 only |
| Runtime dependency | **None** for the single-file and with-runtime packages; `framework` needs the .NET 10 desktop runtime |
| Download size (v1.11.0) | `framework` ≈ 14 MB · `with-runtime` ≈ 115 MB · `singlefile` ≈ 139 MB |
| Data location | `data/` next to the program (settings, logs, reports); `%LOCALAPPDATA%\OwOWinDeployer` when that is read-only |

### Feature Dependencies

| Feature | Dependency / Condition |
|---|---|
| **winget installation** | Windows 10 21H1+ or [App Installer](https://aka.ms/getwinget) manually installed |
| **ConPTY terminal** | Windows 10 Build 17763+ (1809 Redstone 5; disabled automatically on older builds) |
| **WSL management** | WSL 2 enabled (`wsl --install`), Development & operations level |
| **SSH register to GitHub** | `gh` CLI signed in (`gh auth login`) |
| **conda environment** | Miniconda / Anaconda installed and on PATH |
| **vscode-ext install** | VS Code installed (`code` command available) |
| **SFC / DISM / chkdsk** | Administrator privileges (app prompts UAC on demand) |
| **NVMe SMART (internal)** | Administrator privileges (NVMe driver IOCTL) |
| **External drive SMART** | Bundled `smartctl.exe` (ships in `tools/`); admin may be needed |
| **FTP TLS auto-cert** | No extra dependency (X.509 generation is built in) |
| **DPAPI credential encryption** | Windows built-in; no extra dependency |

### Build Requirements (developers only)

| Item | Requirement |
|---|---|
| SDK | [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) |
| IDE (optional) | Visual Studio 2022+ or VS Code + C# Dev Kit |
| Publish script | PowerShell 7 (`pwsh`) or Windows PowerShell 5.1 |

## Windows Blocked the App / "Unknown Publisher" Warning

This application is **not code-signed**. Windows SmartScreen / Defender may block it or warn "Unknown Publisher". **This is not malware** (full source code and CI pipeline are public).

| Situation | Resolution |
|---|---|
| SmartScreen blue dialog | Click "More info → Run anyway" |
| Prefer the ZIP package | Extract and run `OwOWinDeployer.exe` from the folder — less likely to trigger heuristics than the single-file EXE |
| Defender quarantined the file | Go to "Windows Security → Virus & threat protection → Protection history" and restore the file; you can also submit a false-positive report at [Microsoft WDSI](https://www.microsoft.com/wdsi/filesubmission) |
| Permanent fix (developers) | Set repository secrets `SIGN_PFX_BASE64` + `SIGN_PFX_PASSWORD` — the Release CI already includes an Authenticode signing step |

## Usage levels

On first launch the app asks what you will use it for, then gives a short tour. Each level includes the ones before it. Change it any time under Settings → General → Usage.

| Level | Pages added | Software categories added |
|---|---|---|
| Everyday use (default) | Install Center, Backup & Restore, Progress, System Overview, Quick Launch, Pet House, Typing Test, AI Quotas, Logs, About, Settings | System dependencies, office, media, games |
| System maintenance | Power, Maintenance, Disk Cleanup, Processes, Startup items, Environment variables, System Tweaks, My Devices, Clipboard Sync, SSH and remote deploy, Hosts, Network and string tools | Utilities, hardware monitoring, browsers |
| Development & operations | Terminal, Remote Desktop, Service Config, FTP, Batch Deploy, Cloudflare DDNS, WSL, Advanced Tools | All other categories |

Pages above your level can still be found with `Ctrl+K`: the app explains what the page does and what can go wrong, then lets you open it once or switch levels. A level only controls what is shown; it does not change what your account may do. Upgrading keeps what you saw before (Developer Mode on becomes Development & operations).

## Security Notes

- **SSH private keys**: generated fresh per device, never written to `configs/`
- **Config redaction**: tokens, passwords, `api_key`, `secret` fields auto-removed on export; keywords are customizable
- **Registry tweaks**: all changes on the Tweaks page can be reversed from the same page
- **UAC elevation**: requested only when needed (SFC / DISM / system-level PATH writes); not held persistently
- **FTPS**: trust-on-first-use certificate pinning; changed certs are refused
- **WSL**: distro names validated against an allowlist before use in any shell invocation
- **Server configs**: vhost paths reject shell-injection metacharacters

## Known Limitations

- `mingw` / `mingw-builds` need a build picked in the GUI; the CLI cannot install them directly
- ConPTY terminal requires Windows 10 Build 17763+; the terminal page is disabled on older builds
- `manual` items are downloaded from the vendor by hand; `github-release` items need a version picked in the GUI
- Releases are not code-signed; a first OwO! Host install checks SHA-256 only, not the release signature
