# Software list

Which programs are in the catalog, how each is installed, and how to add your own.

`catalog/catalog.json` contains **358 software packages** across 15 categories. Items marked `★` are selected by default in the `dev` / `full` presets.

## Install Method Distribution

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

## Full Software List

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

## Built-in Profiles

| Profile | Includes | Typical Use Case |
|---|---|---|
| `dev` | Fixed list: core toolchain, system pieces, VS Code and Windows Terminal | Lean developer workstation |
| `full` | Fixed list: a full primary machine (not the later additions, nor steam / epic) | Full-featured primary machine |
| `ai-station` | Fixed list: `dev` plus local and cloud AI tools | AI inference / training workstation |

## Extending the Catalog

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
