<p align="center"><img src="assets/branding/app-icon.svg" width="112" alt="OwO! Win Deployer"></p>

# OwO! Win Deployer (owo-win-deployer)

> [!NOTE]
> Found a problem? Please [open an Issue](../../issues). Unsolicited Pull Requests are not accepted.

---

Replicate your Windows development environment, applications, and personal settings on a new PC with one command. Use the built-in system, terminal, FTP, and Cloudflare DDNS tools, or pair two PCs on your LAN to share a clipboard, files, one keyboard and mouse, and a desktop pet that moves between them.

Supports **Chinese (zh) / English (en) / Deutsch (de)** with live in-app language switching.

> **Current version: v2.0.0** &nbsp;|&nbsp; 🌐 [中文说明](README_CH.md)

User guide: [Wiki](https://github.com/Tommy131/OwO-WinDeployer/wiki) · design: [`docs/DESIGN.md`](docs/DESIGN.md) · release notes: [`docs/CHANGELOG.md`](docs/CHANGELOG.md)

## Table of Contents

- [Screenshots](#screenshots)
- [Features](#features)
  - [Multilingual Support](#multilingual-support-v120)
  - [Cloudflare DDNS](#cloudflare-ddns-development--operations)
  - [Security Hardening](#security-hardening-v121)
- [Architecture](#architecture)
- [Quick Start](#quick-start)
- [Build & Development](#build--development-requires-net-sdk-10)
- [CLI Reference](#cli-reference)
- [Software Catalog](#software-catalog)
- [Usage Notes](#usage-notes)
- [License](#license)

---

## Screenshots

> ▶ [Watch the demo video](https://service.owoserver.com/products/deployer) (5:51; choose EN at the top of the page; recorded with v1.8.0 in the Clear look). The screenshots below show the Clear look of v2.1.0 (Classic is still the default; switch under Settings → Appearance). Screenshots and video use demo data.

| Install Center (cards by category · search · tick to install) | Progress (live download / install log) |
| :---: | :---: |
| ![Install Center](assets/images/en/install-center.webp) | ![Progress](assets/images/en/progress.webp) |
| **Backup & Restore (choose which settings to take with you and restore them on another PC)** | **Terminal and CLI (see the plan before applying)** |
| ![Backup & Restore](assets/images/en/backup.webp) | ![Terminal and CLI](assets/images/en/terminal.webp) |
| **FTP client (two panes · live speed and time left)** | **Network tools (ping · performance · site check · port scan)** |
| ![FTP client](assets/images/en/ftp.webp) | ![Network tools](assets/images/en/network-tools.webp) |
| **Disk cleanup (scan, tick, confirm, then delete)** | **Desktop pets and the typing test** |
| ![Disk cleanup](assets/images/en/disk-cleanup.webp) | ![Desktop pets and the typing test](assets/images/en/desktop-pet.webp) |
| **Pet House (a home for every pet · diary · pantry)** | **SFTP / FTPS connections (saved groups · private key option)** |
| ![Pet House](assets/images/en/pet-house.webp) | ![SFTP and FTPS connections](assets/images/en/sftp.webp) |

---

## Features

All milestones are complete:

| Milestone | Summary | Status |
|:---:|---|:---:|
| M1 | Install engine (winget / portable / git / conda / vscode-ext / script) + idempotent detection + path variables + CLI | ✅ |
| M2 | Config apply/capture + secret redaction + env-var management + per-device SSH key generation | ✅ |
| M3 | WPF Software Install Center (icon cards, per-item checkboxes) + live progress + config/export pages | ✅ |
| M4 | Self-contained single-EXE publish + Release CI + multi-machine sync (sync/save) + version locking | ✅ |
| M5 | System management suite (terminal · FTP · processes · services · overview · maintenance · WSL · tweaks · Cloudflare DDNS) + usage levels | ✅ |
| M6 | LAN device pairing and automatic reconnection, shared clipboard, desktop pet hand-over, and Listen Together | ✅ |

### Software Install Center (M1 · M3)

- **358 software packages** (15 categories) displayed as icon cards — check individually or select by group
- **Search** filter + **Profile** switcher (`dev` / `full` / `ai-station`) in one click
- **Install methods**: winget · winget-bundle · portable · git · conda · vscode-ext · exe · script · github-release · github-setup · local · manual
- **Idempotent**: detects already-installed items and skips them; supports dry-run preview
- Right-click menu: Install / Uninstall / Launch / Stop / Restart / Update / View log
- **Tiles or list**: pick either view, remembered for next time
- **Update detection**: matches `winget upgrade` against the package actually installed and marks what can be updated
- **One-click OwO! Host deploy**: downloads the latest release, checks its SHA-256, then runs its own setup command
- Live progress: download speed, ETA, per-item status, scrolling log tail; skip one item, retry the failed ones, continue after an interruption
- **Uninstalling deletes only the files of that program**; the settings to be removed are listed first and go to the Recycle Bin

### Backup & Restore (M2)

- **Three guided steps**: only apps found on this computer are listed (editors, terminals, dev tools, utilities, Claude Code / Codex / Antigravity), plus any files and folders you add
- One archive; preview every change on the other computer before restoring, and undo afterwards
- The app's own settings, pets and connections can be backed up as well
- Keys and passwords are masked by default (the target keeps its own values); AI agent logins are never backed up
- SSH keys **generated fresh per device** (ed25519), one-click register to GitHub
- The `export` / `apply-config` commands still manage configs through the `configs/` folder

### Multi-Machine Sync (M4)

- `catalog/lock.json` pins installed versions for reproducible installs across machines
- `git pull` → apply configs + show install plan (`sync` command)
- Hostname → profile mapping (`catalog/hosts.json`), automatically picks the right preset per machine
- Migration kit: pack configs + software list into a ZIP for transfer to a new device

### Terminal (M5)

- **ConPTY pseudo-console**: full interactive support for PowerShell / cmd / ssh / vim, including password prompts
- **VT100/ANSI emulator**: 16-color, 256-color, 24-bit true color, 5,000-line scrollback
- **Multi-session**: tabbed terminals, a configurable shell catalog (PowerShell / cmd / WSL etc.), named sessions with an edit dialog
- **Visual effects**: Hacker-FX (green phosphor · glow · scanlines) + CodeRain matrix rain — toggle each independently in settings, persisted across restarts
- Shell switching, live PTY resize; close-confirmation dialog to prevent accidental tab close

### Network & Developer Tools (System maintenance)

- **Hosts manager**: grouped mappings with notes and switches, automatic backups, and a UAC prompt for each write only
- **Remote desktop**: saved connections to Windows, Ubuntu GNOME, xrdp/KDE and VNC, with drive sharing over RDP (Development & operations)
- **Network tools**: ping, TCP/UDP performance, site checks and a parallel port scanner
- **String tools**: Base64, URL, JSON, UUID, hash and password generator

### FTP Server & Client (M5)

- **Self-hosted FTP/FTPS server**: custom port, active/passive mode, TLS encryption, concurrent connection limit
- **User & permission group management**: fine-grained read/write permissions; MLSD perm facts advertised to the client (disables unavailable actions automatically)
- **Several shared folders**: each user or group can have aliases to more folders, read-only if you like
- **Auto-generated TLS certificate** (self-signed X.509 RSA 2048-bit, no manual openssl required)
- **SFTP / FTPS / FTP client**: two equal sides, each showing this computer or any connected server; drag files and folders from Explorer or between the sides
- **Several servers at once**: one queue for uploads, downloads and direct server-to-server copies (streamed through memory, nothing written to the local disk)
- **Multi-select batch transfer**: Ctrl/Shift-select files and folders; batch upload / download / delete; Explorer-style right-click preserves multi-selection
- **Resume and compare**: an interrupted file continues where it stopped; for files that exist, compare size and date and decide one by one
- **Live transfer speed + ETA**: pre-scans total size, samples progress every 0.5 s
- **Connection dialog**: open, create, save and delete connections in a separate window; saved passwords are encrypted with DPAPI
- **Groups for saved connections**: drag to move or sort, Ctrl-drag to copy, clone a connection with its login
- **SFTP login** with a password or a private key file (OpenSSH, PEM or PuTTY format); the host key is confirmed on first connect and a changed one is reported
- **FTPS trust-on-first-use (TOFU)**: records the certificate SHA-256 on first connect (`ftp_trust.json`); a changed cert is refused as a potential MITM
- 15-second connect/TLS timeout; persistent config (port / TLS / encoding / rate limit etc.)

### My Devices (M6)

- Pair two PCs on the LAN with a six-digit code. Pick the other PC from discovery or enter its IP address manually. Paired PCs reconnect automatically over TLS. Each feature needs both PCs to enable it.
- **Clipboard Sync** shares text and images on a two-way board. Preview or copy an entry, add text manually, and delete individual shared entries on both PCs. Clearing the view affects only your PC. Automatic mirroring to the Windows clipboard and saving history to disk are off by default.
- **Pet follows you** keeps one pet on both PCs: it goes to the PC you type on, by its own way of flying, digging, or climbing. Send it from its menu or drag it across the screen edge. The chosen pet, names, diary, and habits stay the same on both. Progress made while disconnected is merged.
- **Listen Together** lets your pet dance to the music on the paired PC and tells you which song is playing. Beat, tempo, mood, energy, title, and artist are sent, never sound.
- **Send files** by dropping, pasting, or from the FTP client. Transfers resume after a lost connection, are verified, and never overwrite a file.
- **Keyboard and mouse sharing**: push the pointer past the screen edge to control the other PC. No other program is needed. Press Esc three times or Ctrl+Alt+F12 to return.
- **Live typing** shows what you type on one PC on the other. It is off by default, encrypted, and leaves out password fields, password managers, terminals, and pasted text.
- To migrate clipboard sharing, upgrade both PCs to **2.0.0** and pair them once in **My Devices**.

### Process Manager (M5)

- **Tree view grouped by application**: real-time CPU / RAM display
- Filter, bulk actions (launch / kill / restart)
- Icons extracted from running processes, automatically grouped

### System Overview (M5)

- CPU · RAM · disk · battery · Windows activation status at a glance
- **Enhanced SMART**: bundled `smartctl` (ships with every release) reads internal NVMe/SATA **and external USB** drives; auto-detects ASMedia / JMicron / Realtek USB bridge chips; NVMe health log + full ATA attribute table; prompts admin relaunch when permissions are insufficient
- Disk type badge: NVMe / SSD / HDD / USB
- **Safe USB eject**: per-card eject button; offers force-eject (dismount volumes + release handles) when the OS rejects the request; removes the card from the UI immediately on success
- One-click export of installed software inventory (CSV / HTML / JSON)

### System Maintenance (M5)

- **Repair tools**: one-click SFC · DISM /RestoreHealth · chkdsk (UAC elevated on demand)
- **Network reset**: TCP/IP stack · Winsock · DNS cache
- Icon cache rebuild
- **Event log digest**: last 7 days of critical/error events summarized

### Disk Cleanup (System maintenance)

- **Caches and leftovers**: Windows temp and update caches, Recycle Bin, browser and editor caches, npm / pip / NuGet / Gradle / Cargo / Go caches, Claude Code / Codex / Gemini CLI logs and history, model and automation-browser caches
- **Project build output**: scan any folder or a whole drive for `node_modules`, `.venv`, `bin/obj`, `target`, `dist` and the git worktrees coding agents leave behind
- Scan, tick, confirm; only caches that rebuild themselves are ticked by default. Files tracked by git, worktrees with uncommitted changes and whatever a junction points to are left alone

### WSL (M5 · Development & operations)

- Distribution list · online install · set default · start / stop
- Export backup (TAR) · uninstall a distribution · uninstall WSL

### System Tweaks (M5 · System maintenance)

- Reversible registry toggles — live-reads current state before each change:
  - Show file extensions / show hidden files
  - Dark / light mode
  - Classic context menu (Win 11)
  - Disable telemetry · other common Explorer options

### Service Manager (M5)

- Configure Windows service startup type (Automatic / Manual / Disabled)
- Start · stop · restart · real-time status monitoring

### Startup Items (M5)

- Read/write registry `Run` / `RunOnce` (HKCU + HKLM)
- Enable / disable with audit log

### Advanced Tools (M5 · Development & operations)

- Environment health check (duplicate/broken PATH entries, missing `*_HOME` vars)
- `catalog.json` validation (CI-friendly, exit code 1 on error)
- Generate `lock.json` (version snapshot)
- Export `winget configure` DSC YAML (for Intune / GPO / SCCM)
- Offline deployment kit (pre-download + bundle)
- Migration kit export / restore

### Navigation & Desktop Widget

- **Global search**: press `Ctrl+K` to open any page, tool or software
- **Collapsible sidebar and status bar**: more room for the page, and running tasks visible everywhere
- **Desktop pets**: an owl, two budgies, a hamster and a cat that type along, dance to your music, hug the pointer when you pick them up, can be fed and petted, and show Caps/Num/Scroll Lock; keys and sound are never stored. They grow through 20 levels, dream, go on trips, keep a diary, know their favourite songs, have small daily tasks and can remind you to go to bed. Each lives in a home of its own that slowly fills with decorations. [Make your own](docs/wiki/Desktop-Pet.md) and share it
- **Typing test**: speed and accuracy in Chinese, English and German
- **AI quotas**: what is left of Claude Code, Codex, Antigravity, DeepSeek, Kimi and OpenRouter accounts, in green / yellow / red by remaining share; the desktop pet can watch them and tell you which one runs low and when it resets
- **Quick launch**: your own list of apps, files, sites and commands, with a desktop widget
- **Service config**: nginx / Apache / Tomcat configuration and virtual hosts
- **Power and environment variables**: switch power plans, edit user and system variables
- **Widgets and alerts**: audio waveform widget, hardware temperature monitor with spoken alerts
- **Self-update**: the app can find and install its own new releases

### System Tray (M5)

- Minimize to tray for background operation
- Right-click quick menu: start / stop / restart FTP server, cached web-service status (async probed)
- Quick-navigate to any main-window page

### Multilingual Support (v1.2.0+)

- **Live language switching**: Chinese (zh) / English (en) / Deutsch (de) — no restart required, all UI text updates instantly
- **First-run auto-detect**: follows the OS UI language (zh / de preferred; otherwise defaults to English)
- **CLI**: `--lang zh/en/de` flag or `WINDEPLOY_LANG` environment variable
- Software catalog summaries translated via `catalog/i18n/{en,de}.json` sidecars; 3,100+ UI keys × 3 languages
- Confirm dialogs use localized button labels (not fixed to the OS language)
- `scripts/check-i18n.ps1` enforces key-set and placeholder parity across all three languages

### Cloudflare DDNS (Development & operations)

- Manage DNS records (A / AAAA / CNAME / MX / TXT etc.) via the Cloudflare API
- **Auto DDNS**: polls the machine's public IP on a timer and updates the designated A record when the IP changes — ideal for residential dynamic-IP connections
- Multiple domains / records supported; toggle Cloudflare proxy (orange cloud) per record
- Config (API token · Zone · records) stored locally with encryption; tray menu shows current DDNS status

### Security Hardening (v1.2.1)

- **FTPS certificate pinning (TOFU)**: first-connect fingerprint recorded; subsequent mismatch is refused with a clear warning
- **WSL injection protection**: WSL operations invoke `wsl.exe` directly via `ArgumentList` (no cmd shell), distribution names validated against a strict allowlist
- **Web server config injection protection**: vhost `server_name` / document root / cert paths reject `;{}#"` and newline characters, preventing directive injection into nginx/Apache configs
- **EXE installer SHA-256 verification**: when the catalog provides a `sha256` field, the downloaded installer is verified before execution
- **ViewModel event leak fix**: transient VMs (software detail, service detail) are properly disposed on navigate-away, eliminating static `CultureChanged` subscription leaks

### App Reliability

- **Global crash handler**: catches unhandled exceptions on the UI thread, AppDomain, and Tasks; writes `crash.log` and shows an error dialog — the app stays alive instead of silently crashing to the desktop

### Settings & Appearance

- Two looks: Classic (default, after Windows 11) and Clear (after macOS), one click to switch, no restart
- Your picture and nickname at the top of the sidebar, kept on this computer
- Light / dark theme, live toggle
- Path variable configuration (`${DevRoot}` / `${ToolsDir}`)
- Repository URL and mirror source
- Custom redaction keywords
- **Language picker**: instant switch between zh / en / de in the settings page
- **Usage level**: choose which pages and software categories are shown, and replay the tour (see [Usage levels](#usage-levels))

---

## Architecture

```
OwO-WinDeployer/
├── src/
│   ├── OwOWinDeployer.Core/          # Pure library: install engine, config sync, disk cleanup, i18n, models
│   │   ├── Catalog/             # Manifest loading, validation, path variables
│   │   ├── Engine/              # Orchestration, detection, install methods, update and uninstall
│   │   ├── Config/              # Config apply / capture / redaction
│   │   ├── DiskClean/           # Cache list, project build output scan, safe delete
│   │   ├── Export/              # DSC export
│   │   ├── I18n/                # Localizer (embedded zh/en/de JSON)
│   │   └── Models/ · Net/ · Util/
│   ├── OwOWinDeployer.Cli/           # Command-line entry point (thin wrapper)
│   ├── OwOWinDeployer.App/           # WPF GUI
│   │   ├── Views/ · ViewModels/ # Grouped by feature (folder = sub-namespace)
│   │   ├── Services/            # System integration (Sys · Net · Software · Terminal · Ftp · Infra …)
│   │   └── Behaviors/
│   ├── OwOWinDeployer.Core.Tests/    # xUnit tests
│   └── OwOWinDeployer.App.Tests/
├── catalog/
│   ├── catalog.json             # Software manifest (358 items)
│   ├── i18n/{en,de}.json        # Translated summaries
│   ├── profiles/                # Presets (dev · full · ai-station)
│   └── hosts.example.json       # Hostname → preset template
├── configs/                     # Dotfile store (personal data is git-ignored)
├── assets/                      # Icons and screenshots
├── pets/                        # Community pets (index.json)
├── tools/                       # Bundled smartctl
├── bootstrap/bootstrap.ps1      # Bare-metal bootstrap
├── scripts/                     # build.ps1 · check-i18n.ps1 · check-version-sync.ps1 · preview.ps1
├── docs/                        # DESIGN.md (authoritative) · CHANGELOG.md · wiki/
├── .github/workflows/release.yml
└── OwOWinDeployer.sln
```

### Layer Summary

| Layer | Project | Notes |
|---|---|---|
| Engine | `OwOWinDeployer.Core` | Pure .NET 10 library; no registry/WMI dependency (usable in CLI and GUI) |
| CLI | `OwOWinDeployer.Cli` | Thin wrapper exposing 16 commands; suitable for scripts and CI |
| GUI | `OwOWinDeployer.App` | WPF MVVM; system integration (WMI · ConPTY · P/Invoke) isolated to this layer |

### Key Design Principles

- **Data / engine separation**: `catalog.json` is pure data; adding software requires no engine changes
- **Idempotent installs**: detect-then-install; safe to re-run
- **Path variables**: `${DevRoot}` / `${ToolsDir}` set once on first run, work across machines
- **Security-first**: SSH private keys generated per device, never committed; exports auto-redact secrets
- **Usage levels**: registry, WSL and other advanced pages are not shown until you choose a level that includes them

---

## Quick Start

### Bare-Metal Bootstrap (no .NET required on target machine)

```powershell
irm https://raw.githubusercontent.com/Tommy131/OwO-WinDeployer/main/bootstrap/bootstrap.ps1 | iex
```

The script checks winget and git, clones the repository, downloads the latest `OwOWinDeployer.exe` and launches it.

### Direct Download

Download one ZIP from [Releases](../../releases), extract it and run `OwOWinDeployer.exe`:

| File | Contents | No .NET needed |
|---|---|:---:|
| `OwO-Win-Deployer-v<ver>-win-x64-singlefile.zip` | **Recommended**: a single GUI executable plus data folders; the CLI is `owowindeployer-cli.exe` / `owodeploy.exe` | ✅ |
| `…-win-x64-with-runtime.zip` | Multi-file with the runtime included, CLI under `cli/`; fewer antivirus false positives | ✅ |
| `…-win-x64-framework.zip` | Smallest; needs the [.NET 10 desktop runtime](https://dotnet.microsoft.com/download/dotnet/10.0) | ❌ |

The bare `OwOWinDeployer.exe` on the release page has no `catalog/` or other data folders; the bootstrap script above uses it.

---

## Build & Development (requires .NET SDK 10)

```powershell
# Build the full solution
dotnet build OwOWinDeployer.sln

# Run the GUI
dotnet run --project src/OwOWinDeployer.App

# Run the CLI
dotnet run --project src/OwOWinDeployer.Cli -- list
dotnet run --project src/OwOWinDeployer.Cli -- plan  --profile dev
dotnet run --project src/OwOWinDeployer.Cli -- apply --profile dev --yes
```

### Build release packages (locally, same variants as the release CI)

```powershell
powershell -ExecutionPolicy Bypass -File scripts/build.ps1
# Prompts which variant(s) to build (default: framework only). Each becomes one ZIP under build/
# (GUI + CLI + catalog/configs/assets/tools); intermediate folders are removed after zipping:
#   OwO-Win-Deployer-v<ver>-win-x64-framework.zip     (framework-dependent, smallest — needs .NET 10 desktop runtime)
#   OwO-Win-Deployer-v<ver>-win-x64-singlefile.zip    (self-contained single OwOWinDeployer.exe)
#   OwO-Win-Deployer-v<ver>-win-x64-with-runtime.zip  (self-contained, multi-file — no .NET needed on target)
# The singlefile variant also leaves build/OwOWinDeployer.exe, runnable as-is.

# Skip the prompt with -Variant (framework | singlefile | with-runtime | all):
powershell -ExecutionPolicy Bypass -File scripts/build.ps1 -Variant all
powershell -ExecutionPolicy Bypass -File scripts/build.ps1 -Variant singlefile -Run   # build, then launch
```

Pushing a `v*` tag triggers `.github/workflows/release.yml`, which builds the three ZIP variants and the GUI executable and attaches them to a GitHub Release.

---

## CLI Reference

```
owowindeployer <command> [options]
# or use the shorter alias:
owodeploy <command> [options]
```

| Command | Description |
|---|---|
| `list` | List all catalog software (optional `--category` filter) |
| `plan` | Show install / already-installed plan (no execution, dry-run) |
| `apply` | Execute installation (`--silent` unattended · `--locked` pin to lock.json versions · `--log <file>` write log) |
| `apply-config` | Apply configs (VS Code / Git / env… according to `applyWhen` policy) |
| `export` | Capture local configs back to the repository (auto-redacts tokens / keys) |
| `ssh-setup [--register]` | Generate a per-device ed25519 SSH key and apply SSH config (`--register` adds it to GitHub) |
| `sync` | `git pull` → apply configs + show install plan |
| `save [--message m] [--push]` | Commit config changes (`--push` to push to remote) |
| `doctor` | Environment health check: duplicate/broken PATH entries, invalid `*_HOME` vars |
| `validate` | Validate `catalog.json` (CI-friendly, exit code 1 on error) |
| `lock` | Snapshot installed versions to `catalog/lock.json` (reproducible across machines) |
| `export-dsc [--out f]` | Export as `winget configure` DSC YAML for Intune / GPO / SCCM |
| `inventory [--format csv\|json\|html] [--out f]` | Export installed software inventory |
| `download-only [--out d]` | Pre-download installer packages only (offline / USB deployment) |
| `migrate --export <dir> \| --import <dir>` | Export / restore migration kit (configs + software list) |
| `hash [--all] [--write]` | Download portable packages and compute SHA-256 (`--write` updates catalog.json) |

### Common Options

| Option | Description |
|---|---|
| `--profile <name>` | Select a preset (`dev` / `full` / `ai-station`) |
| `--only <id,…>` | Work on these items only |
| `--category <name>` | Work on one category only |
| `--all` | Work on every item |
| `--yes` | Skip confirmation prompts |
| `--silent` | Unattended: implies `--yes` for `apply` and turns colored output off |
| `--locked` | Install versions pinned in `lock.json` |
| `--log <file>` | Also write the output to a log file |
| `--catalog <path>` | Use another `catalog.json` |
| `--lang zh\|en\|de` | Override UI / output language |

---

## Software Catalog

`catalog/catalog.json` contains **358 software packages** across 15 categories. Items marked `★` are selected by default in the `dev` / `full` presets.

### Install Method Distribution

| Method | Description | Count |
|---|---|:---:|
| `winget` | Windows Package Manager (silent, automatic) | 329 |
| `github-release` | Pick a version from GitHub Releases | 9 |
| `manual` | Official website download (no automated source available) | 7 |
| `portable` | Download ZIP, auto-extract, add to PATH | 6 |
| `git` | `git clone` + add to PATH | 1 |
| `winget-bundle` | Batch winget (multiple IDs in one pass) | 1 |
| `vscode-ext` | VS Code extension bulk install | 1 |
| `exe` | Download and run installer directly | 1 |
| `local` | Pre-staged local installer package | 1 |
| `github-setup` | Latest release, SHA-256 check, then the program's own setup command | 1 |

### Full Software List

<details>
<summary><b>🛠 dev — Development Toolchain (50 items)</b></summary>

| ID | Name | Description | Method |
|---|---|---|---|
| ★ git | Git | Distributed version control | winget |
| ★ gh | GitHub CLI | GitHub command line | winget |
| ★ nodejs | Node.js 24 | JavaScript runtime | winget |
| ★ python | Python 3.10 | Python interpreter | winget |
| ★ miniconda | Miniconda3 | Python environment & package manager | winget |
| pwsh | PowerShell 7 | Cross-platform PowerShell (syncs $PROFILE config) | winget |
| ★ jdk17 | Oracle JDK 17 | Java Development Kit | winget |
| ★ go | Go | Go language toolchain | winget |
| ★ dotnet-sdk | .NET SDK 10 | .NET software development kit | winget |
| ★ cmake | CMake | Cross-platform build system | winget |
| ★ ffmpeg | FFmpeg | Audio/video processing tool | winget |
| ★ pandoc | Pandoc | Document format converter | winget |
| mingw | MinGW-w64 (WinLibs) | GCC/G++ toolchain (build picked & downloaded automatically) | portable |
| mingw-builds | MinGW-builds (niXman) | GCC/G++ toolchain, niXman builds (build picked & downloaded automatically, needs 7-Zip) | portable |
| flutter | Flutter + Dart | Cross-platform UI SDK (mobile development) | git |
| docker-desktop | Docker Desktop | Container development environment | winget |
| rust | Rust | Rust toolchain (rustup) | winget |
| php | PHP | PHP interpreter (multiple versions coexist; pick one at install, PHP_HOME set automatically) | portable |
| lua | Lua | Lua interpreter (Lua for Windows, LUA_HOME set automatically) | winget |
| github-desktop | GitHub Desktop | Git GUI client (official GitHub) | winget |
| nvm-windows | nvm for Windows | Node.js version manager | winget |
| bun | Bun | Fast JavaScript runtime / package manager | winget |
| deno | Deno | Secure JavaScript / TypeScript runtime | winget |
| yarn | Yarn | JavaScript package manager | winget |
| temurin-jdk21 | Eclipse Temurin JDK 21 | Open-source OpenJDK 21 (Adoptium) | winget |
| postgresql | PostgreSQL 17 | Relational database | winget |
| uv | uv | Python package and environment manager | winget |
| pnpm | pnpm | Disk-efficient Node package manager | winget |
| nodejs-lts | Node.js LTS | JavaScript runtime (long-term support) | winget |
| ruby | Ruby + DevKit | Ruby runtime with build toolchain | winget |
| julia | Julia | Language for scientific computing | winget |
| zig | Zig | Systems language and C cross-compiler | winget |
| llvm | LLVM / Clang | C/C++ compiler toolchain | winget |
| vs-buildtools | VS 2022 Build Tools | MSVC build tools without the IDE | winget |
| neovim | Neovim | Extensible terminal editor | winget |
| lazygit | lazygit | Terminal UI for Git | winget |
| tortoisegit | TortoiseGit | Git inside File Explorer | winget |
| sourcetree | Sourcetree | Graphical Git client | winget |
| fork | Fork | Fast graphical Git client | winget |
| gitkraken | GitKraken | Cross-platform Git client | winget |
| terraform | Terraform | Infrastructure as code | winget |
| kubectl | kubectl | Kubernetes command line | winget |
| helm | Helm | Kubernetes package manager | winget |
| azure-cli | Azure CLI | Azure command line | winget |
| aws-cli | AWS CLI | AWS command line | winget |
| podman-desktop | Podman Desktop | Desktop app for containers and Kubernetes | winget |
| jq | jq | Command-line JSON processor | winget |
| ripgrep | ripgrep | Very fast code search | winget |
| starship | Starship | Cross-shell prompt | winget |
| oh-my-posh | Oh My Posh | Prompt theme engine | winget |
</details>

<details>
<summary><b>⚙️ system — System Essentials (8 items)</b></summary>

| ID | Name | Description | Method |
|---|---|---|---|
| ★ vcredist | VC++ 运行库合集 | Visual C++ runtimes 2010–2015+ | winget-bundle |
| ★ windows-terminal | Windows Terminal | Modern terminal (syncs settings.json) | winget |
| huorong | 火绒安全 | Security / antivirus (manual download from website) | manual |
| dotnet-desktop-runtime | .NET 8 桌面运行时 | Runs .NET 8 desktop apps | winget |
| directx | DirectX 运行库 | DirectX parts older games need | winget |
| webview2 | WebView2 运行时 | Needed by apps that embed web pages | winget |
| java-runtime | Java 运行环境 8 | Runs older Java programs | winget |
| xna | XNA 运行库 | Needed by some indie games | winget |
</details>

<details>
<summary><b>💻 ide — Editors & IDEs (22 items)</b></summary>

| ID | Name | Description | Method |
|---|---|---|---|
| ★ vscode | VS Code | Editor (with ~80 extensions) | winget |
| ★ vscode-ext | VS Code 扩展 | Bulk-install ~80 extensions | vscode-ext |
| vs2026 | Visual Studio 2026 | Heavyweight C++/.NET IDE (optional) | winget |
| android-studio | Android Studio | Android development IDE (optional) | winget |
| arduino | Arduino IDE | Arduino development (optional) | winget |
| unity-hub | Unity Hub | Game engine (optional) | winget |
| sublime-merge | Sublime Merge | Git client | winget |
| visual-studio | Visual Studio 2022 | Heavyweight C++/.NET IDE (Community) | winget |
| sublime-text | Sublime Text | Text / code editor | winget |
| intellij-idea-ce | IntelliJ IDEA CE | Java IDE (Community Edition) | winget |
| pycharm-ce | PyCharm CE | Python IDE (Community Edition) | winget |
| jetbrains-toolbox | JetBrains Toolbox | JetBrains IDE manager | winget |
| vscodium | VSCodium | VS Code builds without telemetry | winget |
| zed | Zed | High-performance code editor | winget |
| clion | CLion | C/C++ IDE | winget |
| goland | GoLand | Go IDE | winget |
| rider | Rider | .NET IDE | winget |
| webstorm | WebStorm | Web development IDE | winget |
| datagrip | DataGrip | Database IDE | winget |
| intellij-idea-ultimate | IntelliJ IDEA Ultimate | Java and Kotlin IDE (Ultimate) | winget |
| dev-cpp | Dev-C++ | C/C++ IDE common in teaching | winget |
| rstudio | RStudio | IDE for R | winget |
</details>

<details>
<summary><b>🤖 ai — AI Tools (21 items)</b></summary>

| ID | Name | Description | Method |
|---|---|---|---|
| comfyui | ComfyUI Desktop | AI image-generation workflow | winget |
| stability-matrix | Stability Matrix | Stable Diffusion package manager (pick a GitHub release, filtered by platform) | github-release |
| lmstudio | LM Studio | Run local large language models | winget |
| ollama | Ollama | Run local large language models (with GUI) | winget |
| llama-cpp | llama.cpp | C++ LLM inference engine (llama-cli / llama-server) | winget |
| claude | Claude | AI assistant desktop app | winget |
| windsurf | Windsurf | AI editor | winget |
| hermes-agent | Hermes Agent | Nous Research AI agent desktop app (official installer) | exe |
| codex | Codex CLI | OpenAI Codex command-line coding assistant | winget |
| codex-app | Codex (GUI) | OpenAI Codex GUI (manual download from website) | manual |
| ima-copilot | ima.copilot | Tencent ima smart workspace | winget |
| cursor | Cursor | AI code editor | winget |
| claude-code | Claude Code | AI coding agent in the terminal | winget |
| github-copilot-cli | GitHub Copilot CLI | Copilot in the terminal | winget |
| cherry-studio | Cherry Studio | Desktop client for many models | winget |
| jan | Jan | Open-source assistant that runs offline | winget |
| chatbox | Chatbox | AI chat client | winget |
| gpt4all | GPT4All | Local LLM chat | winget |
| doubao | 豆包 | ByteDance AI assistant | winget |
| trae | Trae | AI code editor | winget |
| yuanbao | 腾讯元宝 | Tencent AI assistant | winget |
</details>

<details>
<summary><b>💬 office — Office & Messaging (38 items)</b></summary>

| ID | Name | Description | Method |
|---|---|---|---|
| wechat | 微信 | Instant messaging | winget |
| discord | Discord | Voice / text community | winget |
| whatsapp | WhatsApp | Instant messaging | winget |
| wecom | 企业微信 | Enterprise messaging | winget |
| feishu | 飞书 | Collaborative office suite | winget |
| tencent-meeting | 腾讯会议 | Video conferencing | winget |
| qq | QQ | Tencent QQ instant messaging | winget |
| tim | TIM | QQ Office, the lightweight edition | winget |
| dingtalk | 钉钉 | Alibaba DingTalk office collaboration | winget |
| wps | WPS Office | Kingsoft office suite (Writer / Spreadsheets / Presentation) | winget |
| telegram | Telegram | Instant messaging | winget |
| zoom | Zoom | Video conferencing | winget |
| foxmail | Foxmail | Email client | winget |
| acrobat-reader | Adobe Acrobat Reader | PDF reader (official Adobe) | winget |
| foxit-reader | Foxit PDF Reader | Foxit PDF reader | winget |
| sumatra-pdf | SumatraPDF | Lightweight PDF / e-book reader | winget |
| libreoffice | LibreOffice | Open-source office suite (docs / sheets / slides) | winget |
| notion | Notion | Notes / knowledge base / collaboration | winget |
| obsidian | Obsidian | Local Markdown knowledge base | winget |
| joplin | Joplin | Open-source notes / to-do | winget |
| thunderbird | Mozilla Thunderbird | Email client | winget |
| slack | Slack | Team messaging | winget |
| teams | Microsoft Teams | Team collaboration / video meetings | winget |
| signal | Signal | End-to-end encrypted messaging | winget |
| microsoft-office | Microsoft 365 应用 | Word, Excel, PowerPoint (subscription) | winget |
| onlyoffice | ONLYOFFICE | Open-source office suite | winget |
| logseq | Logseq | Outliner knowledge base | winget |
| siyuan | 思源笔记 | Local-first knowledge management | winget |
| xmind | XMind | Mind mapping | winget |
| pdf-xchange-editor | PDF-XChange Editor | PDF reading and annotation | winget |
| pdfsam | PDFsam Basic | Split and merge PDFs | winget |
| calibre | Calibre | E-book library | winget |
| zotero | Zotero | Reference manager | winget |
| anki | Anki | Spaced-repetition flashcards | winget |
| marktext | MarkText | Open-source Markdown editor | winget |
| tencent-docs | 腾讯文档 | Collaborative online documents | winget |
| emclient | eM Client | Mail and calendar client | winget |
| youdao-note | 有道云笔记 | Cloud notes | winget |
</details>

<details>
<summary><b>🎬 media — Media & Entertainment (36 items)</b></summary>

| ID | Name | Description | Method |
|---|---|---|---|
| obs | OBS Studio | Screen recording / live streaming | winget |
| vlc | VLC | Media player | winget |
| irfanview | IrfanView | Image viewer | winget |
| netease-music | 网易云音乐 | Music streaming | winget |
| qq-music | QQ音乐 | Music streaming | winget |
| douyin | 抖音 | Short video (desktop edition) | winget |
| bilibili | 哔哩哔哩 | Bilibili desktop app | winget |
| bilibili-livehime | 哔哩哔哩直播姬 | Bilibili official live-streaming tool | winget |
| potplayer | PotPlayer | Multimedia player | winget |
| foobar2000 | foobar2000 | Lightweight audio player | winget |
| spotify | Spotify | Music streaming | winget |
| itunes | iTunes | Apple media management | winget |
| handbrake | HandBrake | Video transcoding | winget |
| gimp | GIMP | Open-source image editor | winget |
| krita | Krita | Digital painting / illustration | winget |
| inkscape | Inkscape | Vector graphics editor | winget |
| blender | Blender | 3D modeling / animation / rendering | winget |
| paint-net | Paint.NET | Image editor (lightweight Photoshop alternative) | winget |
| audacity | Audacity | Audio recording / editing | winget |
| mpv | mpv | Minimal high-performance video player | winget |
| mpc-hc | MPC-HC | Classic video player (Media Player Classic) | winget |
| shotcut | Shotcut | Open-source video editor | winget |
| kdenlive | Kdenlive | Multi-track video editor | winget |
| jianying | 剪映专业版 | Short-video editor | winget |
| capcut | CapCut | Short-video editor (international) | winget |
| aimp | AIMP | Lightweight audio player | winget |
| k-lite | K-Lite 解码包 | Common audio and video codecs | winget |
| xnviewmp | XnView MP | Image viewer and batch converter | winget |
| imageglass | ImageGlass | Lightweight image viewer | winget |
| figma | Figma | Collaborative interface design | winget |
| darktable | darktable | RAW photo workflow | winget |
| jellyfin-player | Jellyfin Media Player | Jellyfin client | winget |
| tencent-video | 腾讯视频 | Video streaming | winget |
| iqiyi | 爱奇艺 | Video streaming | winget |
| yt-dlp | yt-dlp | Command-line video downloader | winget |
| imagemagick | ImageMagick | Command-line image processing | winget |
</details>

<details>
<summary><b>🗄 db-api — Databases & API Tools (23 items)</b></summary>

| ID | Name | Description | Method |
|---|---|---|---|
| dbgate | DbGate | Database client | winget |
| apifox | Apifox | API debugging | winget |
| winscp | WinSCP | SFTP / SCP client | winget |
| postman | Postman | API debugging | winget |
| dbeaver | DBeaver | Universal database client | winget |
| redis-insight | Redis Insight | Redis GUI client | winget |
| mongodb-compass | MongoDB Compass | MongoDB GUI client | winget |
| heidisql | HeidiSQL | MySQL / MariaDB client | winget |
| putty | PuTTY | SSH / Telnet client | winget |
| pgadmin | pgAdmin 4 | PostgreSQL GUI management tool | winget |
| insomnia | Insomnia | REST / GraphQL API client | winget |
| navicat | Navicat Premium | Database manager (commercial) | winget |
| bruno | Bruno | Offline API client | winget |
| tableplus | TablePlus | Lightweight database client | winget |
| sqlite-browser | DB Browser for SQLite | SQLite GUI | winget |
| redis-desktop-manager | Another Redis Desktop Manager | Redis GUI client | winget |
| mysql-workbench | MySQL Workbench | Official MySQL GUI | winget |
| ssms | SQL Server Management Studio | SQL Server management | winget |
| mobaxterm | MobaXterm | SSH and X11 toolbox | winget |
| tabby | Tabby | Modern terminal and SSH client | winget |
| termius | Termius | SSH client synced across devices | winget |
| charles | Charles | HTTP debugging proxy | winget |
| fiddler | Fiddler Classic | HTTP debugger | winget |
</details>

<details>
<summary><b>🌐 server — Server Components (8 items)</b></summary>

| ID | Name | Description | Method |
|---|---|---|---|
| nginx | nginx | High-performance web server / reverse proxy (portable, manageable under Service Config) | portable |
| apache | Apache HTTP Server | Apache 2.4 web server (Apache Lounge official Win64 build, needs VC++ 2026/VS18 x64 runtimes) | portable |
| tomcat | Apache Tomcat 10 | Java Servlet container (portable, CATALINA_HOME set automatically) | portable |
| owo-host | OwO! Host | Host management panel: watch this machine and manage VMware VMs from a browser (one-click deploy, LAN only) | github-setup |
| caddy | Caddy | Web server with automatic HTTPS | winget |
| mariadb | MariaDB | MySQL-compatible database | winget |
| mysql | MySQL Server | Relational database | winget |
| mongodb | MongoDB | Document database | winget |
| grafana | Grafana | Monitoring dashboards | winget |
</details>

<details>
<summary><b>🖥 vm — Virtualization (7 items)</b></summary>

| ID | Name | Description | Method |
|---|---|---|---|
| vmware | VMware Workstation | Virtualization (auto-extracts a local installer if present, otherwise manual download from website) | local |
| virtualbox | VirtualBox | Open-source virtual machines | winget |
| qemu | QEMU | Emulator and virtualizer | winget |
| multipass | Multipass | Ubuntu VMs with one command | winget |
| wsl | WSL | Windows Subsystem for Linux | winget |
| ubuntu-wsl | Ubuntu 24.04 (WSL) | Ubuntu distribution for WSL | winget |
| bluestacks | BlueStacks | Android emulator | winget |
</details>

<details>
<summary><b>🎮 games — Game Platforms (26 items)</b></summary>

| ID | Name | Description | Method |
|---|---|---|---|
| steam | Steam | Game platform client (client only) | winget |
| epic | Epic Games | Game platform client (client only) | winget |
| watt-toolkit | Watt Toolkit | Steam++ game / network acceleration (pick a GitHub release, filtered by platform) | github-release |
| openspeedy | OpenSpeedy | Game / program speed-changer (pick a GitHub release to download) | github-release |
| creaminstaller | CreamInstaller | Steam/Epic DLC unlocker (pick a GitHub release to download) | github-release |
| ubisoft-connect | Ubisoft Connect | Ubisoft game platform | winget |
| ea-app | EA app | EA game platform | winget |
| battlenet | Battle.net | Blizzard game platform | winget |
| gog-galaxy | GOG Galaxy | GOG game platform | winget |
| faceit | FACEIT | Leading independent competitive gaming platform (CS2, etc.) | winget |
| faceit-ac | FACEIT Anti-Cheat | FACEIT anti-cheat client (required for ranked matches) | winget |
| 5e-client | 5E对战平台 | Chinese CS2 competitive platform (5EPlay) | winget |
| pw-arena | 完美世界竞技平台 | Chinese CS2 / Dota2 competitive platform | winget |
| lol-cn | 英雄联盟 | China server client, published by Tencent (manual download from the official site) | manual |
| valorant-cn | 无畏契约 | China server client, published by Tencent (manual download from the official site) | manual |
| parsec | Parsec | Low-latency remote streaming | winget |
| moonlight | Moonlight | Game streaming client | winget |
| sunshine | Sunshine | Game streaming host | winget |
| playnite | Playnite | One library for all launchers | winget |
| curseforge | CurseForge | Game mod manager | winget |
| minecraft | Minecraft Launcher | Minecraft launcher | winget |
| retroarch | RetroArch | Frontend for emulators | winget |
| geforce-now | GeForce NOW | Cloud gaming | winget |
| amazon-games | Amazon Games | Amazon games launcher | winget |
| itch | itch | Indie game store | winget |
| heroic | Heroic Launcher | Open-source launcher for Epic and GOG | winget |
</details>

<details>
<summary><b>🌍 browser — Browsers (13 items)</b></summary>

| ID | Name | Description | Method |
|---|---|---|---|
| chrome | Google Chrome | Web browser | winget |
| qq-browser | QQ浏览器 | Web browser | winget |
| firefox | Mozilla Firefox | Web browser | winget |
| edge | Microsoft Edge | Web browser | winget |
| brave | Brave | Privacy browser (built-in ad blocking) | winget |
| opera | Opera | Opera browser | winget |
| vivaldi | Vivaldi | Highly customizable browser | winget |
| librewolf | LibreWolf | Privacy-focused Firefox fork | winget |
| tor-browser | Tor Browser | Anonymous browsing | winget |
| firefox-developer | Firefox 开发者版 | Firefox for developers | winget |
| zen-browser | Zen Browser | Calm Firefox-based browser | winget |
| floorp | Floorp | Customisable Firefox-based browser | winget |
| cent-browser | 百分浏览器 | Enhanced Chromium | winget |
</details>

<details>
<summary><b>🔀 proxy — Proxy Tools (11 items)</b></summary>

| ID | Name | Description | Method |
|---|---|---|---|
| v2rayn | v2rayN | Proxy / VPN client | winget |
| cc-switch | CC Switch | Local proxy gateway for AI services / API channel switcher (pick a GitHub release to download) | github-release |
| ngrok | ngrok | Secure tunneling / reverse proxy | winget |
| clash-verge | Clash Verge Rev | GUI client for the Clash core | winget |
| hiddify | Hiddify | Multi-protocol proxy client | winget |
| tailscale | Tailscale | Mesh VPN on WireGuard | winget |
| zerotier | ZeroTier | Virtual LAN | winget |
| wireguard | WireGuard | Lightweight VPN | winget |
| openvpn-connect | OpenVPN Connect | OpenVPN client | winget |
| cloudflare-warp | Cloudflare WARP | Cloudflare encrypted egress | winget |
| cloudflared | cloudflared | Cloudflare Tunnel client | winget |
</details>

<details>
<summary><b>📖 dict — Dictionary (6 items)</b></summary>

| ID | Name | Description | Method |
|---|---|---|---|
| de-assist | 德语助手 | German dictionary / learning tool | winget |
| deepl | DeepL | Machine translation | winget |
| goldendict | GoldenDict-ng | Open-source dictionary lookup | winget |
| copytranslator | CopyTranslator | Translate on copy | winget |
| iciba | 金山词霸 | Dictionary and translation | winget |
| youdao-translate | 网易有道翻译 | Chinese-English translation and dictionary | winget |
</details>

<details>
<summary><b>🔧 hwmon — Hardware Monitoring & Overclocking (19 items)</b></summary>

| ID | Name | Description | Method |
|---|---|---|---|
| crystaldiskinfo | CrystalDiskInfo | Disk S.M.A.R.T health monitor | winget |
| hwinfo | HWiNFO | Hardware info / sensor monitoring | winget |
| cpu-z | CPU-Z | CPU / motherboard / memory info | winget |
| gpu-z | GPU-Z | Graphics card info / sensors | winget |
| crystaldiskmark | CrystalDiskMark | Disk read/write benchmark | winget |
| furmark | FurMark 2 | GPU burn-in / stress test | winget |
| msi-afterburner | MSI Afterburner | GPU overclocking / fan / monitoring | winget |
| rtss | RivaTuner Statistics Server | Frame-rate display / FPS limiter / on-screen overlay (RTSS) | winget |
| ryzen-dram-calc | Ryzen DRAM Calculator | Ryzen memory overclock timing calculator (manual download from website) | manual |
| aida64 | AIDA64 Extreme | Hardware report and stress test (commercial) | winget |
| hwmonitor | HWMonitor | Temperature and voltage readings | winget |
| fancontrol | Fan Control | Fan curve control | winget |
| libre-hardware-monitor | Libre Hardware Monitor | Open-source hardware monitor | winget |
| openrgb | OpenRGB | One app for RGB lighting | winget |
| ddu | Display Driver Uninstaller | Removes graphics drivers completely | winget |
| nvcleanstall | NVCleanstall | Slim NVIDIA driver install | winget |
| occt | OCCT | Stability stress test | winget |
| geekbench | Geekbench 6 | Cross-platform benchmark | winget |
| cinebench | Cinebench R23 | CPU rendering benchmark | winget |
</details>

<details>
<summary><b>🧰 tools — Utilities (68 items)</b></summary>

| ID | Name | Description | Method |
|---|---|---|---|
| snipaste | Snipaste | Screenshot / pin tool | winget |
| screentogif | ScreenToGif | Screen recording to GIF | winget |
| 7zip | 7-Zip | Compression / extraction tool | winget |
| little-navmap | Little Navmap | Flight-sim navigation map (manual download from website) | manual |
| m365-e5-renew | Microsoft365 E5 Renew Plus | Auto-renew M365 E5 developer subscription (portable, manual download from website) | manual |
| ntpwedit | NTPWEdit | Reset Windows local account password (pick a GitHub release to download) | github-release |
| everything | Everything | Instant file-name search | winget |
| sharex | ShareX | Screenshot / screen recording / file sharing | winget |
| powertoys | PowerToys | Microsoft Windows utility suite (pick a GitHub release, filtered by platform) | github-release |
| dism-plus | Dism++ | System slimming / cleanup / maintenance (pick a GitHub release to download) | github-release |
| typora | Typora | Markdown editor | winget |
| utools | uTools | Productivity toolbox / launcher | winget |
| thunder | 迅雷 | Download manager | winget |
| baidu-netdisk | 百度网盘 | Cloud storage | winget |
| aliyundrive | 阿里云盘 | Cloud storage | winget |
| winrar | WinRAR | Compression / extraction | winget |
| bandizip | Bandizip | Compression / extraction | winget |
| notepad-plus-plus | Notepad++ | Text / code editor | winget |
| anydesk | AnyDesk | Remote desktop | winget |
| todesk | ToDesk | Remote desktop | winget |
| teamviewer | TeamViewer | Remote desktop | winget |
| usbipd | usbipd-win | Share local USB devices with a remote Linux machine | winget |
| geek-uninstaller | Geek Uninstaller | Thorough uninstaller | winget |
| qbittorrent | qBittorrent | Open-source BitTorrent client | winget |
| motrix | Motrix | Full-featured downloader (HTTP / BT / magnet) | winget |
| rufus | Rufus | Bootable USB drive creator | winget |
| wiztree | WizTree | Disk space analyzer (fast) | winget |
| ccleaner | CCleaner | System cleanup / optimization | winget |
| winmerge | WinMerge | File / folder diff and merge | winget |
| flow-launcher | Flow Launcher | Quick launcher / search | winget |
| google-drive | Google Drive | Google Drive sync | winget |
| dropbox | Dropbox | Cloud storage / file sync | winget |
| veracrypt | VeraCrypt | Disk / partition encryption | winget |
| bitwarden | Bitwarden | Open-source password manager | winget |
| keepassxc | KeePassXC | Local password vault | winget |
| wireshark | Wireshark | Network protocol analyzer | winget |
| sysinternals | Sysinternals Suite | Microsoft system utilities suite (Process Explorer, etc.) | winget |
| autohotkey | AutoHotkey | Hotkeys and automation scripts | winget |
| ditto | Ditto | Clipboard history | winget |
| quicklook | QuickLook | Preview files with Space | winget |
| rainmeter | Rainmeter | Desktop widgets | winget |
| startallback | StartAllBack | Classic Start menu and taskbar | winget |
| explorerpatcher | ExplorerPatcher | Restores the older taskbar | winget |
| revo-uninstaller | Revo Uninstaller | Uninstall and remove leftovers | winget |
| nilesoft-shell | Nilesoft Shell | Custom context menu | winget |
| trafficmonitor | TrafficMonitor | Network and load in the taskbar | winget |
| quark-cloud | 夸克网盘 | Cloud drive client | winget |
| localsend | LocalSend | Send files over the local network | winget |
| syncthing | Syncthing | Peer-to-peer file sync | winget |
| peazip | PeaZip | Open-source archiver | winget |
| teracopy | TeraCopy | Fast copy with verification | winget |
| etcher | balenaEtcher | Write images to USB drives | winget |
| ventoy | Ventoy | Multi-ISO boot drive | winget |
| greenshot | Greenshot | Open-source screenshots | winget |
| pixpin | PixPin | Screenshots, pinning, long capture | winget |
| listary | Listary | File search and launcher | winget |
| quicker | Quicker | Mouse-driven quick actions | winget |
| translucenttb | TranslucentTB | Transparent taskbar | winget |
| eartrumpet | EarTrumpet | Per-app volume control | winget |
| flux | f.lux | Warmer screen at night | winget |
| ultraviewer | UltraViewer | Remote assistance | winget |
| windirstat | WinDirStat | Disk usage analysis | winget |
| spacesniffer | SpaceSniffer | Disk usage as a treemap | winget |
| recuva | Recuva | Recover deleted files | winget |
| diskgenius | DiskGenius | Partitioning and data recovery | winget |
| 1password | 1Password | Password manager (subscription) | winget |
| cryptomator | Cryptomator | Encrypts files in cloud storage | winget |
| rustdesk | RustDesk | Open-source remote desktop (pick a GitHub release) | github-release |
| tigervnc | TigerVNC Viewer | Open-source VNC remote desktop viewer | winget |
</details>

### Built-in Profiles

| Profile | Includes | Typical Use Case |
|---|---|---|
| `dev` | Fixed list: core toolchain, system pieces, VS Code and Windows Terminal | Lean developer workstation |
| `full` | Fixed list: a full primary machine (not the later additions, nor steam / epic) | Full-featured primary machine |
| `ai-station` | Fixed list: `dev` plus local and cloud AI tools | AI inference / training workstation |

### Extending the Catalog

Just edit `catalog/catalog.json` — no engine changes required. Example entry:

```jsonc
{
  "id": "nodejs",
  "name": "Node.js 24",
  "category": "dev",
  "default": true,
  "install": { "method": "winget", "id": "OpenJS.NodeJS" },
  "detect": { "cmd": "node" },
  "config": {
    "source": "configs/nodejs",
    "files": [".npmrc"],
    "applyWhen": "ifInstalled"
  }
}
```

---

## Usage Notes

### Runtime & System Requirements

#### Minimum Requirements (GUI / CLI)

| Item | Requirement |
|---|---|
| OS | Windows 10 1809 (Build 17763) or later |
| Architecture | x64 only |
| Runtime dependency | **None** for the single-file and with-runtime packages; `framework` needs the .NET 10 desktop runtime |
| Download size (v1.11.0) | `framework` ≈ 14 MB · `with-runtime` ≈ 115 MB · `singlefile` ≈ 139 MB |
| Data location | `data/` next to the program (settings, logs, reports); `%LOCALAPPDATA%\OwOWinDeployer` when that is read-only |

#### Feature Dependencies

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

#### Build Requirements (developers only)

| Item | Requirement |
|---|---|
| SDK | [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) |
| IDE (optional) | Visual Studio 2022+ or VS Code + C# Dev Kit |
| Publish script | PowerShell 7 (`pwsh`) or Windows PowerShell 5.1 |

### Windows Blocked the App / "Unknown Publisher" Warning

This application is **not code-signed**. Windows SmartScreen / Defender may block it or warn "Unknown Publisher". **This is not malware** (full source code and CI pipeline are public).

| Situation | Resolution |
|---|---|
| SmartScreen blue dialog | Click "More info → Run anyway" |
| Prefer the ZIP package | Extract and run `OwOWinDeployer.exe` from the folder — less likely to trigger heuristics than the single-file EXE |
| Defender quarantined the file | Go to "Windows Security → Virus & threat protection → Protection history" and restore the file; you can also submit a false-positive report at [Microsoft WDSI](https://www.microsoft.com/wdsi/filesubmission) |
| Permanent fix (developers) | Set repository secrets `SIGN_PFX_BASE64` + `SIGN_PFX_PASSWORD` — the Release CI already includes an Authenticode signing step |

### Usage levels

On first launch the app asks what you will use it for, then gives a short tour. Each level includes the ones before it. Change it any time under Settings → General → Usage.

| Level | Pages added | Software categories added |
|---|---|---|
| Everyday use (default) | Install Center, Backup & Restore, Progress, System Overview, Quick Launch, Pet House, Typing Test, AI Quotas, Logs, About, Settings | System dependencies, office, media, games |
| System maintenance | Power, Maintenance, Disk Cleanup, Processes, Startup items, Environment variables, System Tweaks, My Devices, Clipboard Sync, SSH and remote deploy, Hosts, Network and string tools | Utilities, hardware monitoring, browsers |
| Development & operations | Terminal, Remote Desktop, Service Config, FTP, Batch Deploy, Cloudflare DDNS, WSL, Advanced Tools | All other categories |

Pages above your level can still be found with `Ctrl+K`: the app explains what the page does and what can go wrong, then lets you open it once or switch levels. A level only controls what is shown; it does not change what your account may do. Upgrading keeps what you saw before (Developer Mode on becomes Development & operations).

### Security Notes

- **SSH private keys**: generated fresh per device, never written to `configs/`
- **Config redaction**: tokens, passwords, `api_key`, `secret` fields auto-removed on export; keywords are customizable
- **Registry tweaks**: all changes on the Tweaks page can be reversed from the same page
- **UAC elevation**: requested only when needed (SFC / DISM / system-level PATH writes); not held persistently
- **FTPS**: trust-on-first-use certificate pinning; changed certs are refused
- **WSL**: distro names validated against an allowlist before use in any shell invocation
- **Server configs**: vhost paths reject shell-injection metacharacters

### Known Limitations

- `mingw` / `mingw-builds` need a build picked in the GUI; the CLI cannot install them directly
- ConPTY terminal requires Windows 10 Build 17763+; the terminal page is disabled on older builds
- `manual` items are downloaded from the vendor by hand; `github-release` items need a version picked in the GUI
- Releases are not code-signed; a first OwO! Host install checks SHA-256 only, not the release signature

---

## Third-Party Dependencies

This app is built on the following open-source libraries — many thanks to their authors. Each is used under its own license.

| Library | Version | Purpose | License |
|---|---|---|---|
| [.NET 10 · WPF](https://dotnet.microsoft.com/) | 10.0 | The app framework and UI the whole application runs on | MIT |
| [NAudio](https://github.com/naudio/NAudio) | 2.2.1 | Audio capture and signal processing for the desktop waveform widget and pet beat detection | MIT |
| [AvalonEdit](https://github.com/icsharpcode/AvalonEdit) | 6.3.0.90 | Code editor with line numbers and syntax highlighting (service-config editor) | MIT |
| [SSH.NET](https://github.com/sshnet/SSH.NET) | 2026.0.1 | SSH protocol behind the SFTP client (cryptography from BouncyCastle, MIT) | MIT |
| [BouncyCastle.Cryptography](https://github.com/bcgit/bc-csharp) | 2.7.0 | J-PAKE for My Devices and fleet deployment pairing. Also used by SSH.NET | MIT |
| [LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) | 0.9.4 | Hardware sensors (CPU/GPU power, temperature, load) for the system overview / temperature monitor | MPL-2.0 / MIT |
| [System.Speech](https://www.nuget.org/packages/System.Speech) | 9.0.0 | System text-to-speech for the hardware temperature voice alerts | MIT |
| [Microsoft PowerToys](https://github.com/microsoft/PowerToys) | Optional | Can be installed from the Install Center | MIT |
| [smartmontools](https://www.smartmontools.org/) (`tools/smartctl.exe`) | 7.5 | Bundled stand-alone program that reads drive SMART data | GPL-2.0 |

---

## License

> **Edition: Community** — this open-source build is provided **free, for personal study and research only**. Commercial use of any kind is not permitted; for a commercial license contact the author (see below).

This project is released to the public under the **CC BY-NC-SA 4.0** (Creative Commons Attribution-NonCommercial-ShareAlike 4.0 International) license. Full terms: [`LICENSE`](LICENSE).

### License Summary

| Right | Description |
|---|---|
| **Attribution (BY)** | You must credit the author and indicate whether changes were made |
| **NonCommercial (NC)** | You may not use this project or derivatives for commercial purposes |
| **ShareAlike (SA)** | Modified / derivative works must be released under the same license |

### Permitted Uses

- Personal learning, research, and non-commercial projects
- Copying, modifying, and redistributing under the three conditions above

### Prohibited Uses

- Using this project or any derivative in commercial products, services, or for profit
- Publishing a modified version as closed-source
- Removing or altering copyright notices

### Author's Reserved Rights

**HanskiJay** (GitHub: **Tommy131**) is the sole copyright holder and is **not bound by the NonCommercial restriction**. The author retains all rights, including commercial use and the right to issue the software under different terms (dual-licensing).

**Commercial licensing inquiries**: hanskijay@owoblog.com · <https://service.owoserver.com>

---

Copyright © 2026 HanskiJay (GitHub: [Tommy131](https://github.com/Tommy131)) · <hanskijay@owoblog.com> · <https://hanskijay.dev/>
