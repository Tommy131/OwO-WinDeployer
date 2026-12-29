# Features in detail

What every page can do. How to use them is on their own pages.

## Software Install Center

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

## Backup & Restore

- **Three guided steps**: only apps found on this computer are listed (editors, terminals, dev tools, utilities, Claude Code / Codex / Antigravity), plus any files and folders you add
- One archive; preview every change on the other computer before restoring, and undo afterwards
- The app's own settings, pets and connections can be backed up as well
- Keys and passwords are masked by default (the target keeps its own values); AI agent logins are never backed up
- SSH keys **generated fresh per device** (ed25519), one-click register to GitHub
- The `export` / `apply-config` commands still manage configs through the `configs/` folder

## Multi-Machine Sync

- `catalog/lock.json` pins installed versions for reproducible installs across machines
- `git pull` → apply configs + show install plan (`sync` command)
- Hostname → profile mapping (`catalog/hosts.json`), automatically picks the right preset per machine
- Migration kit: pack configs + software list into a ZIP for transfer to a new device

## Terminal

- **ConPTY pseudo-console**: full interactive support for PowerShell / cmd / ssh / vim, including password prompts
- **VT100/ANSI emulator**: 16-color, 256-color, 24-bit true color, 5,000-line scrollback
- **Multi-session**: tabbed terminals, a configurable shell catalog (PowerShell / cmd / WSL etc.), named sessions with an edit dialog
- **Visual effects**: Hacker-FX (green phosphor · glow · scanlines) + CodeRain matrix rain — toggle each independently in settings, persisted across restarts
- Shell switching, live PTY resize; close-confirmation dialog to prevent accidental tab close

## Network & Developer Tools (System maintenance)

- **Hosts manager**: grouped mappings with notes and switches, automatic backups, and a UAC prompt for each write only
- **Remote desktop**: saved connections to Windows, Ubuntu GNOME, xrdp/KDE and VNC, with drive sharing over RDP (Development & operations)
- **Network tools**: ping, TCP/UDP performance, site checks and a parallel port scanner
- **String tools**: Base64, URL, JSON, UUID, hash and password generator

## FTP Server & Client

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

## My Devices

- Pair two PCs on the LAN with a six-digit code. Pick the other PC from discovery or enter its IP address manually. Paired PCs reconnect automatically over TLS. Each feature needs both PCs to enable it.
- **Copy and paste files**: copy files or folders on one PC and press Ctrl+V on the other.
- **Clipboard Sync** shares text and images on a two-way board. Preview or copy an entry, add text manually, and delete individual shared entries on both PCs. Clearing the view affects only your PC. Automatic mirroring to the Windows clipboard and saving history to disk are off by default.
- **Pet follows you** keeps one pet on both PCs: it goes to the PC you type on, by its own way of flying, digging, or climbing. Send it from its menu or drag it across the screen edge. The chosen pet, names, diary, and habits stay the same on both. Progress made while disconnected is merged.
- **Listen Together** lets your pet dance to the music on the paired PC and tells you which song is playing. Beat, tempo, mood, energy, title, and artist are sent, never sound.
- **Send files** by dropping, pasting, or from the FTP client. Transfers resume after a lost connection, are verified, and never overwrite a file.
- **Keyboard and mouse sharing**: push the pointer past the screen edge to control the other PC. No other program is needed. Press Esc three times or Ctrl+Alt+F12 to return.
- **Live typing** shows what you type on one PC on the other. It is off by default, encrypted, and leaves out password fields, password managers, terminals, and pasted text.
- To migrate clipboard sharing, upgrade both PCs to **2.0.0** and pair them once in **My Devices**.

## Process Manager

- **Tree view grouped by application**: real-time CPU / RAM display
- Filter, bulk actions (launch / kill / restart)
- Icons extracted from running processes, automatically grouped

## System Overview

- CPU · RAM · disk · battery · Windows activation status at a glance
- **Enhanced SMART**: bundled `smartctl` (ships with every release) reads internal NVMe/SATA **and external USB** drives; auto-detects ASMedia / JMicron / Realtek USB bridge chips; NVMe health log + full ATA attribute table; prompts admin relaunch when permissions are insufficient
- Disk type badge: NVMe / SSD / HDD / USB
- **Safe USB eject**: per-card eject button; offers force-eject (dismount volumes + release handles) when the OS rejects the request; removes the card from the UI immediately on success
- One-click export of installed software inventory (CSV / HTML / JSON)

## System Maintenance

- **Repair tools**: one-click SFC · DISM /RestoreHealth · chkdsk (UAC elevated on demand)
- **Network reset**: TCP/IP stack · Winsock · DNS cache
- Icon cache rebuild
- **Event log digest**: last 7 days of critical/error events summarized

## Disk Cleanup (System maintenance)

- **Caches and leftovers**: Windows temp and update caches, Recycle Bin, browser and editor caches, npm / pip / NuGet / Gradle / Cargo / Go caches, Claude Code / Codex / Gemini CLI logs and history, model and automation-browser caches
- **Project build output**: scan any folder or a whole drive for `node_modules`, `.venv`, `bin/obj`, `target`, `dist` and the git worktrees coding agents leave behind
- Scan, tick, confirm; only caches that rebuild themselves are ticked by default. Files tracked by git, worktrees with uncommitted changes and whatever a junction points to are left alone

## WSL

- Distribution list · online install · set default · start / stop
- Export backup (TAR) · uninstall a distribution · uninstall WSL

## System Tweaks

- Reversible registry toggles — live-reads current state before each change:
  - Show file extensions / show hidden files
  - Dark / light mode
  - Classic context menu (Win 11)
  - Disable telemetry · other common Explorer options

## Service Manager

- Configure Windows service startup type (Automatic / Manual / Disabled)
- Start · stop · restart · real-time status monitoring

## Startup Items

- Read/write registry `Run` / `RunOnce` (HKCU + HKLM)
- Enable / disable with audit log

## Advanced Tools

- Environment health check (duplicate/broken PATH entries, missing `*_HOME` vars)
- `catalog.json` validation (CI-friendly, exit code 1 on error)
- Generate `lock.json` (version snapshot)
- Export `winget configure` DSC YAML (for Intune / GPO / SCCM)
- Offline deployment kit (pre-download + bundle)
- Migration kit export / restore

## Navigation & Desktop Widget

- **Global search**: press `Ctrl+K` to open any page, tool or software
- **Collapsible sidebar and status bar**: more room for the page, and running tasks visible everywhere
- **Desktop pets**: an owl, two budgies, a hamster and a cat that type along, dance to your music, hug the pointer when you pick them up, can be fed and petted, and show Caps/Num/Scroll Lock; keys and sound are never stored. They grow through 20 levels, dream, go on trips, keep a diary, know their favourite songs, have small daily tasks and can remind you to go to bed. Each lives in a home of its own that slowly fills with decorations. [Make your own](https://github.com/Tommy131/OwO-WinDeployer/blob/main/docs/wiki/Desktop-Pet.md) and share it
- **Typing test**: speed and accuracy in Chinese, English and German
- **AI quotas**: what is left of Claude Code, Codex, Antigravity, DeepSeek, Kimi and OpenRouter accounts, in green / yellow / red by remaining share; the desktop pet can watch them and tell you which one runs low and when it resets
- **Quick launch**: your own list of apps, files, sites and commands, with a desktop widget
- **Service config**: nginx / Apache / Tomcat configuration and virtual hosts
- **Power and environment variables**: switch power plans, edit user and system variables
- **Widgets and alerts**: audio waveform widget, hardware temperature monitor with spoken alerts
- **Self-update**: the app can find and install its own new releases

## System Tray

- Minimize to tray for background operation
- Right-click quick menu: start / stop / restart FTP server, cached web-service status (async probed)
- Quick-navigate to any main-window page

## Multilingual Support

- **Live language switching**: Chinese (zh) / English (en) / Deutsch (de) — no restart required, all UI text updates instantly
- **First-run auto-detect**: follows the OS UI language (zh / de preferred; otherwise defaults to English)
- **CLI**: `--lang zh/en/de` flag or `WINDEPLOY_LANG` environment variable
- Software catalog summaries translated via `catalog/i18n/{en,de}.json` sidecars; 3,100+ UI keys × 3 languages
- Confirm dialogs use localized button labels (not fixed to the OS language)
- `scripts/check-i18n.ps1` enforces key-set and placeholder parity across all three languages

## Cloudflare DDNS (Development & operations)

- Manage DNS records (A / AAAA / CNAME / MX / TXT etc.) via the Cloudflare API
- **Auto DDNS**: polls the machine's public IP on a timer and updates the designated A record when the IP changes — ideal for residential dynamic-IP connections
- Multiple domains / records supported; toggle Cloudflare proxy (orange cloud) per record
- Config (API token · Zone · records) stored locally with encryption; tray menu shows current DDNS status

## Security Hardening

- **FTPS certificate pinning (TOFU)**: first-connect fingerprint recorded; subsequent mismatch is refused with a clear warning
- **WSL injection protection**: WSL operations invoke `wsl.exe` directly via `ArgumentList` (no cmd shell), distribution names validated against a strict allowlist
- **Web server config injection protection**: vhost `server_name` / document root / cert paths reject `;{}#"` and newline characters, preventing directive injection into nginx/Apache configs
- **EXE installer SHA-256 verification**: when the catalog provides a `sha256` field, the downloaded installer is verified before execution
- **ViewModel event leak fix**: transient VMs (software detail, service detail) are properly disposed on navigate-away, eliminating static `CultureChanged` subscription leaks

## App Reliability

- **Global crash handler**: catches unhandled exceptions on the UI thread, AppDomain, and Tasks; writes `crash.log` and shows an error dialog — the app stays alive instead of silently crashing to the desktop

## Settings & Appearance

- Two looks: Classic (default, after Windows 11) and Clear (after macOS), one click to switch, no restart
- Your picture and nickname at the top of the sidebar, which can sync between two PCs
- Light / dark theme, live toggle
- Path variable configuration (`${DevRoot}` / `${ToolsDir}`)
- Repository URL and mirror source
- Custom redaction keywords
- **Language picker**: instant switch between zh / en / de in the settings page
- **Usage level**: choose which pages and software categories are shown, and replay the tour (see [Usage levels](Requirements-and-Safety))
