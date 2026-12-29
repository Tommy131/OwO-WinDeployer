# 软件清单

清单里有哪些软件、用什么方式安装、怎么自己加。

`catalog/catalog.json` 包含 **358 个软件条目**，覆盖 15 个类别。标注 `★` 的条目在 `dev` / `full` 预设中默认选中。

## 安装方式分布

| 方式 | 说明 | 数量 |
|---|---|:---:|
| `winget` | Windows 包管理器（自动静默） | 329 |
| `github-release` | 从 GitHub Release 选版下载 | 9 |
| `manual` | 官网手动下载（无自动安装源） | 7 |
| `portable` | 下载 ZIP 自动解压 + 加入 PATH | 6 |
| `git` | git clone + 加入 PATH | 1 |
| `winget-bundle` | 批量 winget（多个 ID） | 1 |
| `vscode-ext` | VS Code 扩展批量安装 | 1 |
| `exe` | 直接下载安装包运行 | 1 |
| `local` | 预置本地安装包 | 1 |
| `github-setup` | 下载最新发行版、校验 SHA-256，运行程序自带的安装命令 | 1 |

## 完整软件列表

<details>
<summary><b>🛠 dev — 开发工具链（50 项）</b></summary>

| ID | 名称 | 说明 | 方式 |
|---|---|---|---|
| ★ git | Git | 分布式版本控制 | winget |
| ★ gh | GitHub CLI | GitHub 命令行 | winget |
| ★ nodejs | Node.js 24 | JavaScript 运行时 | winget |
| ★ python | Python 3.10 | Python 解释器 | winget |
| ★ miniconda | Miniconda3 | Python 环境与包管理 | winget |
| pwsh | PowerShell 7 | 跨平台 PowerShell（同步 $PROFILE 配置） | winget |
| ★ jdk17 | Oracle JDK 17 | Java 开发套件 | winget |
| ★ go | Go | Go 语言工具链 | winget |
| ★ dotnet-sdk | .NET SDK 10 | .NET 软件开发工具包 | winget |
| ★ cmake | CMake | 跨平台构建系统 | winget |
| ★ ffmpeg | FFmpeg | 音视频处理工具 | winget |
| ★ pandoc | Pandoc | 文档格式转换 | winget |
| mingw | MinGW-w64 (WinLibs) | GCC/G++ 工具链（选择编译版自动下载） | portable |
| mingw-builds | MinGW-builds (niXman) | GCC/G++ 工具链 niXman 构建（选择编译版自动下载，需 7-Zip） | portable |
| flutter | Flutter + Dart | 跨平台 UI SDK（移动开发） | git |
| docker-desktop | Docker Desktop | 容器开发环境 | winget |
| rust | Rust | Rust 工具链 (rustup) | winget |
| php | PHP | PHP 解释器（多版本可共存，安装时选择版本，自动设置 PHP_HOME） | portable |
| lua | Lua | Lua 解释器（Lua for Windows，自动设置 LUA_HOME） | winget |
| github-desktop | GitHub Desktop | Git 图形客户端（GitHub 官方） | winget |
| nvm-windows | nvm for Windows | Node.js 多版本管理 | winget |
| bun | Bun | 高性能 JavaScript 运行时 / 包管理 | winget |
| deno | Deno | 安全的 JavaScript / TypeScript 运行时 | winget |
| yarn | Yarn | JavaScript 包管理器 | winget |
| temurin-jdk21 | Eclipse Temurin JDK 21 | 开源 OpenJDK 21（Adoptium） | winget |
| postgresql | PostgreSQL 17 | 关系型数据库 | winget |
| uv | uv | Python 包与环境管理器 | winget |
| pnpm | pnpm | 省磁盘的 Node 包管理器 | winget |
| nodejs-lts | Node.js LTS | JavaScript 运行时（长期支持版） | winget |
| ruby | Ruby + DevKit | Ruby 运行时与编译工具链 | winget |
| julia | Julia | 科学计算语言 | winget |
| zig | Zig | 系统编程语言与 C 交叉编译器 | winget |
| llvm | LLVM / Clang | C/C++ 编译器工具链 | winget |
| vs-buildtools | VS 2022 Build Tools | MSVC 生成工具（不含 IDE） | winget |
| neovim | Neovim | 可扩展的终端编辑器 | winget |
| lazygit | lazygit | Git 终端界面 | winget |
| tortoisegit | TortoiseGit | 资源管理器里的 Git | winget |
| sourcetree | Sourcetree | Git 图形客户端 | winget |
| fork | Fork | 快速的 Git 图形客户端 | winget |
| gitkraken | GitKraken | 跨平台 Git 客户端 | winget |
| terraform | Terraform | 基础设施即代码 | winget |
| kubectl | kubectl | Kubernetes 命令行 | winget |
| helm | Helm | Kubernetes 包管理器 | winget |
| azure-cli | Azure CLI | Azure 命令行 | winget |
| aws-cli | AWS CLI | AWS 命令行 | winget |
| podman-desktop | Podman Desktop | 容器与 Kubernetes 图形管理 | winget |
| jq | jq | 命令行 JSON 处理器 | winget |
| ripgrep | ripgrep | 极快的代码搜索 | winget |
| starship | Starship | 跨 Shell 提示符 | winget |
| oh-my-posh | Oh My Posh | 终端提示符主题引擎 | winget |
</details>

<details>
<summary><b>⚙️ system — 系统基础（8 项）</b></summary>

| ID | 名称 | 说明 | 方式 |
|---|---|---|---|
| ★ vcredist | VC++ 运行库合集 | Visual C++ 运行库 2010–2015+ | winget-bundle |
| ★ windows-terminal | Windows Terminal | 现代终端（同步 settings.json） | winget |
| huorong | 火绒安全 | 安全 / 杀毒软件（官网手动下载） | manual |
| dotnet-desktop-runtime | .NET 8 桌面运行时 | 运行 .NET 8 桌面程序 | winget |
| directx | DirectX 运行库 | 旧游戏需要的 DirectX 组件 | winget |
| webview2 | WebView2 运行时 | 应用内嵌网页所需组件 | winget |
| java-runtime | Java 运行环境 8 | 运行旧版 Java 程序 | winget |
| xna | XNA 运行库 | 部分独立游戏需要 | winget |
</details>

<details>
<summary><b>💻 ide — 编辑器 & IDE（22 项）</b></summary>

| ID | 名称 | 说明 | 方式 |
|---|---|---|---|
| ★ vscode | VS Code | 编辑器（含约 80 个扩展） | winget |
| ★ vscode-ext | VS Code 扩展 | 批量安装约 80 个扩展 | vscode-ext |
| vs2026 | Visual Studio 2026 | 重型 C++/.NET IDE（可选） | winget |
| android-studio | Android Studio | Android 开发 IDE（可选） | winget |
| arduino | Arduino IDE | Arduino 开发（可选） | winget |
| unity-hub | Unity Hub | 游戏引擎（可选） | winget |
| sublime-merge | Sublime Merge | Git 客户端 | winget |
| visual-studio | Visual Studio 2022 | 重型 C++/.NET IDE（社区版） | winget |
| sublime-text | Sublime Text | 文本 / 代码编辑器 | winget |
| intellij-idea-ce | IntelliJ IDEA CE | Java IDE（社区版） | winget |
| pycharm-ce | PyCharm CE | Python IDE（社区版） | winget |
| jetbrains-toolbox | JetBrains Toolbox | JetBrains IDE 管理器 | winget |
| vscodium | VSCodium | 无遥测的 VS Code 构建 | winget |
| zed | Zed | 高性能代码编辑器 | winget |
| clion | CLion | C/C++ IDE | winget |
| goland | GoLand | Go IDE | winget |
| rider | Rider | .NET IDE | winget |
| webstorm | WebStorm | Web 前端 IDE | winget |
| datagrip | DataGrip | 数据库 IDE | winget |
| intellij-idea-ultimate | IntelliJ IDEA Ultimate | Java / Kotlin IDE（旗舰版） | winget |
| dev-cpp | Dev-C++ | C/C++ 教学常用 IDE | winget |
| rstudio | RStudio | R 语言 IDE | winget |
</details>

<details>
<summary><b>🤖 ai — AI 工具（21 项）</b></summary>

| ID | 名称 | 说明 | 方式 |
|---|---|---|---|
| comfyui | ComfyUI Desktop | AI 绘画工作流 | winget |
| stability-matrix | Stability Matrix | Stable Diffusion 工具包管理器（选择 GitHub 发布版，按平台过滤） | github-release |
| lmstudio | LM Studio | 本地大模型运行 | winget |
| ollama | Ollama | 本地大模型运行（含 GUI） | winget |
| llama-cpp | llama.cpp | C++ 大模型推理引擎（llama-cli / llama-server） | winget |
| claude | Claude | AI 助手桌面端 | winget |
| windsurf | Windsurf | AI 编辑器 | winget |
| hermes-agent | Hermes Agent | Nous Research AI 智能体桌面端（官方安装包） | exe |
| codex | Codex CLI | OpenAI Codex 命令行编码助手 | winget |
| codex-app | Codex (GUI) | OpenAI Codex 图形界面（官网手动下载） | manual |
| ima-copilot | ima.copilot | 腾讯 ima 智能工作台 | winget |
| cursor | Cursor | AI 代码编辑器 | winget |
| claude-code | Claude Code | 终端里的 AI 编程助手 | winget |
| github-copilot-cli | GitHub Copilot CLI | Copilot 命令行 | winget |
| cherry-studio | Cherry Studio | 多模型桌面客户端 | winget |
| jan | Jan | 离线运行的开源 AI 助手 | winget |
| chatbox | Chatbox | AI 对话客户端 | winget |
| gpt4all | GPT4All | 本地大模型聊天 | winget |
| doubao | 豆包 | 字节跳动 AI 助手 | winget |
| trae | Trae | AI 代码编辑器 | winget |
| yuanbao | 腾讯元宝 | 腾讯 AI 助手 | winget |
</details>

<details>
<summary><b>💬 office — 办公 & 通讯（38 项）</b></summary>

| ID | 名称 | 说明 | 方式 |
|---|---|---|---|
| wechat | 微信 | 即时通讯 | winget |
| discord | Discord | 语音 / 文字社群 | winget |
| whatsapp | WhatsApp | 即时通讯 | winget |
| wecom | 企业微信 | 企业通讯 | winget |
| feishu | 飞书 | 协作办公 | winget |
| tencent-meeting | 腾讯会议 | 视频会议 | winget |
| qq | QQ | 腾讯 QQ 即时通讯 | winget |
| tim | TIM | QQ 办公简洁版 | winget |
| dingtalk | 钉钉 | 阿里钉钉 办公协作 | winget |
| wps | WPS Office | 金山办公套件（文字 / 表格 / 演示） | winget |
| telegram | Telegram | 即时通讯 | winget |
| zoom | Zoom | 视频会议 | winget |
| foxmail | Foxmail | 邮件客户端 | winget |
| acrobat-reader | Adobe Acrobat Reader | PDF 阅读器（Adobe 官方） | winget |
| foxit-reader | Foxit PDF Reader | 福昕 PDF 阅读器 | winget |
| sumatra-pdf | SumatraPDF | 轻量 PDF / 电子书阅读器 | winget |
| libreoffice | LibreOffice | 开源办公套件（文档 / 表格 / 演示） | winget |
| notion | Notion | 笔记 / 知识库 / 团队协作 | winget |
| obsidian | Obsidian | 本地 Markdown 知识库 | winget |
| joplin | Joplin | 开源笔记 / 待办 | winget |
| thunderbird | Mozilla Thunderbird | 邮件客户端 | winget |
| slack | Slack | 团队沟通协作 | winget |
| teams | Microsoft Teams | 团队协作 / 视频会议 | winget |
| signal | Signal | 端到端加密通讯 | winget |
| microsoft-office | Microsoft 365 应用 | Word / Excel / PowerPoint（需订阅） | winget |
| onlyoffice | ONLYOFFICE | 开源办公套件 | winget |
| logseq | Logseq | 大纲式知识库 | winget |
| siyuan | 思源笔记 | 本地优先的知识管理 | winget |
| xmind | XMind | 思维导图 | winget |
| pdf-xchange-editor | PDF-XChange Editor | PDF 阅读与批注 | winget |
| pdfsam | PDFsam Basic | PDF 拆分与合并 | winget |
| calibre | Calibre | 电子书管理 | winget |
| zotero | Zotero | 文献管理 | winget |
| anki | Anki | 间隔重复记忆卡片 | winget |
| marktext | MarkText | 开源 Markdown 编辑器 | winget |
| tencent-docs | 腾讯文档 | 在线协作文档 | winget |
| emclient | eM Client | 邮件与日历客户端 | winget |
| youdao-note | 有道云笔记 | 云笔记 | winget |
</details>

<details>
<summary><b>🎬 media — 媒体 & 娱乐（36 项）</b></summary>

| ID | 名称 | 说明 | 方式 |
|---|---|---|---|
| obs | OBS Studio | 录屏 / 直播 | winget |
| vlc | VLC | 媒体播放器 | winget |
| irfanview | IrfanView | 看图工具 | winget |
| netease-music | 网易云音乐 | 音乐播放 | winget |
| qq-music | QQ音乐 | 音乐播放 | winget |
| douyin | 抖音 | 短视频（桌面版） | winget |
| bilibili | 哔哩哔哩 | B 站桌面端 | winget |
| bilibili-livehime | 哔哩哔哩直播姬 | B 站官方直播推流工具 | winget |
| potplayer | PotPlayer | 多媒体播放器 | winget |
| foobar2000 | foobar2000 | 轻量音频播放器 | winget |
| spotify | Spotify | 流媒体音乐 | winget |
| itunes | iTunes | 苹果媒体管理 | winget |
| handbrake | HandBrake | 视频转码 | winget |
| gimp | GIMP | 开源图像编辑 | winget |
| krita | Krita | 数字绘画 / 插画 | winget |
| inkscape | Inkscape | 矢量图形编辑 | winget |
| blender | Blender | 3D 建模 / 动画 / 渲染 | winget |
| paint-net | Paint.NET | 图像编辑（轻量 Photoshop 替代） | winget |
| audacity | Audacity | 音频录制 / 编辑 | winget |
| mpv | mpv | 极简高性能视频播放器 | winget |
| mpc-hc | MPC-HC | 经典视频播放器（Media Player Classic） | winget |
| shotcut | Shotcut | 开源视频剪辑 | winget |
| kdenlive | Kdenlive | 多轨视频剪辑 | winget |
| jianying | 剪映专业版 | 短视频剪辑 | winget |
| capcut | CapCut | 剪映国际版 | winget |
| aimp | AIMP | 轻量音频播放器 | winget |
| k-lite | K-Lite 解码包 | 常用音视频解码器 | winget |
| xnviewmp | XnView MP | 图片浏览与批量处理 | winget |
| imageglass | ImageGlass | 轻量看图工具 | winget |
| figma | Figma | 界面设计协作 | winget |
| darktable | darktable | RAW 照片处理 | winget |
| jellyfin-player | Jellyfin Media Player | Jellyfin 客户端 | winget |
| tencent-video | 腾讯视频 | 视频播放 | winget |
| iqiyi | 爱奇艺 | 视频播放 | winget |
| yt-dlp | yt-dlp | 命令行视频下载 | winget |
| imagemagick | ImageMagick | 命令行图像处理 | winget |
</details>

<details>
<summary><b>🗄 db-api — 数据库 & API（23 项）</b></summary>

| ID | 名称 | 说明 | 方式 |
|---|---|---|---|
| dbgate | DbGate | 数据库客户端 | winget |
| apifox | Apifox | API 调试 | winget |
| winscp | WinSCP | SFTP / SCP 客户端 | winget |
| postman | Postman | API 调试 | winget |
| dbeaver | DBeaver | 通用数据库客户端 | winget |
| redis-insight | Redis Insight | Redis 可视化客户端 | winget |
| mongodb-compass | MongoDB Compass | MongoDB 图形客户端 | winget |
| heidisql | HeidiSQL | MySQL / MariaDB 客户端 | winget |
| putty | PuTTY | SSH / Telnet 客户端 | winget |
| pgadmin | pgAdmin 4 | PostgreSQL 图形管理工具 | winget |
| insomnia | Insomnia | REST / GraphQL API 调试 | winget |
| navicat | Navicat Premium | 数据库管理（商业） | winget |
| bruno | Bruno | 离线 API 客户端 | winget |
| tableplus | TablePlus | 轻量数据库客户端 | winget |
| sqlite-browser | DB Browser for SQLite | SQLite 图形工具 | winget |
| redis-desktop-manager | Another Redis Desktop Manager | Redis 图形客户端 | winget |
| mysql-workbench | MySQL Workbench | MySQL 官方图形工具 | winget |
| ssms | SQL Server Management Studio | SQL Server 管理工具 | winget |
| mobaxterm | MobaXterm | SSH / X11 终端套件 | winget |
| tabby | Tabby | 现代终端与 SSH 客户端 | winget |
| termius | Termius | 跨设备 SSH 客户端 | winget |
| charles | Charles | HTTP 抓包代理 | winget |
| fiddler | Fiddler Classic | HTTP 调试工具 | winget |
</details>

<details>
<summary><b>🌐 server — 服务器组件（8 项）</b></summary>

| ID | 名称 | 说明 | 方式 |
|---|---|---|---|
| nginx | nginx | 高性能 Web 服务器 / 反向代理（便携版，可在「服务配置」管理） | portable |
| apache | Apache HTTP Server | Apache 2.4 Web 服务器（Apache Lounge 官方 Win64 构建，需 VC++ 2026/VS18 x64 运行库） | portable |
| tomcat | Apache Tomcat 10 | Java Servlet 容器（便携版，自动设置 CATALINA_HOME） | portable |
| owo-host | OwO! Host | 主机管理面板：浏览器查看本机状态、管理 VMware 虚拟机（一键部署，仅局域网） | github-setup |
| caddy | Caddy | 自动 HTTPS 的 Web 服务器 | winget |
| mariadb | MariaDB | MySQL 兼容数据库 | winget |
| mysql | MySQL Server | 关系型数据库 | winget |
| mongodb | MongoDB | 文档数据库 | winget |
| grafana | Grafana | 监控看板 | winget |
</details>

<details>
<summary><b>🖥 vm — 虚拟化（7 项）</b></summary>

| ID | 名称 | 说明 | 方式 |
|---|---|---|---|
| vmware | VMware Workstation | 虚拟化（有本地安装包则自动解压安装，否则官网手动下载） | local |
| virtualbox | VirtualBox | 开源虚拟机 | winget |
| qemu | QEMU | 硬件模拟与虚拟化 | winget |
| multipass | Multipass | 一条命令起 Ubuntu 虚拟机 | winget |
| wsl | WSL | 适用于 Linux 的 Windows 子系统 | winget |
| ubuntu-wsl | Ubuntu 24.04 (WSL) | WSL 用的 Ubuntu 发行版 | winget |
| bluestacks | BlueStacks | 安卓模拟器 | winget |
</details>

<details>
<summary><b>🎮 games — 游戏平台（26 项）</b></summary>

| ID | 名称 | 说明 | 方式 |
|---|---|---|---|
| steam | Steam | 游戏平台客户端（仅本体） | winget |
| epic | Epic Games | 游戏平台客户端（仅本体） | winget |
| watt-toolkit | Watt Toolkit | Steam++ 游戏 / 网络加速（选择 GitHub 发布版，按平台过滤） | github-release |
| openspeedy | OpenSpeedy | 游戏 / 程序变速工具（选择 GitHub 发布版下载） | github-release |
| creaminstaller | CreamInstaller | Steam/Epic DLC 解锁工具（选择 GitHub 发布版下载） | github-release |
| ubisoft-connect | Ubisoft Connect | 育碧游戏平台 | winget |
| ea-app | EA app | EA 游戏平台 | winget |
| battlenet | Battle.net | 暴雪游戏平台 | winget |
| gog-galaxy | GOG Galaxy | GOG 游戏平台 | winget |
| faceit | FACEIT | 国际主流第三方竞技对战平台（CS2 等） | winget |
| faceit-ac | FACEIT Anti-Cheat | FACEIT 反作弊客户端（打排位赛需要） | winget |
| 5e-client | 5E对战平台 | 国内 CS2 竞技对战平台（5EPlay） | winget |
| pw-arena | 完美世界竞技平台 | 国内 CS2 / Dota2 对战平台 | winget |
| lol-cn | 英雄联盟 | 腾讯代理国服客户端（官网手动下载） | manual |
| valorant-cn | 无畏契约 | 腾讯代理国服客户端（官网手动下载） | manual |
| parsec | Parsec | 低延迟远程串流 | winget |
| moonlight | Moonlight | 游戏串流客户端 | winget |
| sunshine | Sunshine | 游戏串流主机端 | winget |
| playnite | Playnite | 多平台游戏库 | winget |
| curseforge | CurseForge | 游戏模组管理 | winget |
| minecraft | Minecraft Launcher | 我的世界启动器 | winget |
| retroarch | RetroArch | 多平台模拟器前端 | winget |
| geforce-now | GeForce NOW | 云游戏 | winget |
| amazon-games | Amazon Games | Amazon 游戏启动器 | winget |
| itch | itch | 独立游戏平台 | winget |
| heroic | Heroic Launcher | Epic / GOG 开源启动器 | winget |
</details>

<details>
<summary><b>🌍 browser — 浏览器（13 项）</b></summary>

| ID | 名称 | 说明 | 方式 |
|---|---|---|---|
| chrome | Google Chrome | 网页浏览器 | winget |
| qq-browser | QQ浏览器 | 网页浏览器 | winget |
| firefox | Mozilla Firefox | 网页浏览器 | winget |
| edge | Microsoft Edge | 网页浏览器 | winget |
| brave | Brave | 隐私浏览器（内置广告拦截） | winget |
| opera | Opera | Opera 浏览器 | winget |
| vivaldi | Vivaldi | 高度可定制浏览器 | winget |
| librewolf | LibreWolf | 注重隐私的 Firefox 分支 | winget |
| tor-browser | Tor Browser | 匿名浏览 | winget |
| firefox-developer | Firefox 开发者版 | 面向开发者的 Firefox | winget |
| zen-browser | Zen Browser | 简洁的 Firefox 系浏览器 | winget |
| floorp | Floorp | 可定制的 Firefox 系浏览器 | winget |
| cent-browser | 百分浏览器 | 增强版 Chromium | winget |
</details>

<details>
<summary><b>🔀 proxy — 代理工具（11 项）</b></summary>

| ID | 名称 | 说明 | 方式 |
|---|---|---|---|
| v2rayn | v2rayN | 代理 / 科学上网客户端 | winget |
| cc-switch | CC Switch | AI 服务本地代理网关 / API 渠道切换（选择 GitHub 发布版下载） | github-release |
| ngrok | ngrok | 内网穿透 / 安全隧道 | winget |
| clash-verge | Clash Verge Rev | Clash 内核图形客户端 | winget |
| hiddify | Hiddify | 多协议代理客户端 | winget |
| tailscale | Tailscale | 基于 WireGuard 的组网 | winget |
| zerotier | ZeroTier | 虚拟局域网 | winget |
| wireguard | WireGuard | 轻量 VPN | winget |
| openvpn-connect | OpenVPN Connect | OpenVPN 客户端 | winget |
| cloudflare-warp | Cloudflare WARP | Cloudflare 加密出口 | winget |
| cloudflared | cloudflared | Cloudflare 隧道客户端 | winget |
</details>

<details>
<summary><b>📖 dict — 词典（6 项）</b></summary>

| ID | 名称 | 说明 | 方式 |
|---|---|---|---|
| de-assist | 德语助手 | 德语词典 / 学习工具 | winget |
| deepl | DeepL | 机器翻译 | winget |
| goldendict | GoldenDict-ng | 开源词典查询 | winget |
| copytranslator | CopyTranslator | 复制即翻译 | winget |
| iciba | 金山词霸 | 词典与翻译 | winget |
| youdao-translate | 网易有道翻译 | 中英翻译与词典 | winget |
</details>

<details>
<summary><b>🔧 hwmon — 硬件监控 & 超频（19 项）</b></summary>

| ID | 名称 | 说明 | 方式 |
|---|---|---|---|
| crystaldiskinfo | CrystalDiskInfo | 硬盘 S.M.A.R.T 健康监测 | winget |
| hwinfo | HWiNFO | 硬件信息 / 传感器监控 | winget |
| cpu-z | CPU-Z | CPU / 主板 / 内存信息 | winget |
| gpu-z | GPU-Z | 显卡信息 / 传感器 | winget |
| crystaldiskmark | CrystalDiskMark | 磁盘读写跑分 | winget |
| furmark | FurMark 2 | GPU 烤机 / 压力测试 | winget |
| msi-afterburner | MSI Afterburner | 显卡超频 / 风扇 / 监控 | winget |
| rtss | RivaTuner Statistics Server | 帧率显示 / 帧数限制 / 屏幕叠加 (RTSS) | winget |
| ryzen-dram-calc | Ryzen DRAM Calculator | 锐龙内存超频时序计算器（官网手动下载） | manual |
| aida64 | AIDA64 Extreme | 硬件检测与压力测试（商业） | winget |
| hwmonitor | HWMonitor | 温度与电压监控 | winget |
| fancontrol | Fan Control | 风扇曲线控制 | winget |
| libre-hardware-monitor | Libre Hardware Monitor | 开源硬件监控 | winget |
| openrgb | OpenRGB | 统一灯效控制 | winget |
| ddu | Display Driver Uninstaller | 彻底卸载显卡驱动 | winget |
| nvcleanstall | NVCleanstall | 精简安装 NVIDIA 驱动 | winget |
| occt | OCCT | 稳定性压力测试 | winget |
| geekbench | Geekbench 6 | 跨平台性能跑分 | winget |
| cinebench | Cinebench R23 | CPU 渲染跑分 | winget |
</details>

<details>
<summary><b>🧰 tools — 实用工具（68 项）</b></summary>

| ID | 名称 | 说明 | 方式 |
|---|---|---|---|
| snipaste | Snipaste | 截图 / 贴图工具 | winget |
| screentogif | ScreenToGif | 录屏转 GIF | winget |
| 7zip | 7-Zip | 压缩 / 解压工具 | winget |
| little-navmap | Little Navmap | 飞行模拟导航地图（官网手动下载） | manual |
| m365-e5-renew | Microsoft365 E5 Renew Plus | M365 E5 开发者订阅自动续订（便携，官网手动下载） | manual |
| ntpwedit | NTPWEdit | Windows 本地账户密码重置（选择 GitHub 发布版下载） | github-release |
| everything | Everything | 极速文件名搜索 | winget |
| sharex | ShareX | 截图 / 录屏 / 文件分享 | winget |
| powertoys | PowerToys | 微软 Windows 实用工具集（选择 GitHub 发布版，按平台过滤） | github-release |
| dism-plus | Dism++ | 系统精简 / 清理 / 维护（选择 GitHub 发布版下载） | github-release |
| typora | Typora | Markdown 编辑器 | winget |
| utools | uTools | 效率工具箱 / 启动器 | winget |
| thunder | 迅雷 | 下载工具 | winget |
| baidu-netdisk | 百度网盘 | 云存储 | winget |
| aliyundrive | 阿里云盘 | 云存储 | winget |
| winrar | WinRAR | 压缩 / 解压 | winget |
| bandizip | Bandizip | 压缩 / 解压 | winget |
| notepad-plus-plus | Notepad++ | 文本 / 代码编辑器 | winget |
| anydesk | AnyDesk | 远程桌面 | winget |
| todesk | ToDesk | 远程桌面 | winget |
| teamviewer | TeamViewer | 远程桌面 | winget |
| usbipd | usbipd-win | 把本机 USB 设备共享给远程 Linux | winget |
| geek-uninstaller | Geek Uninstaller | 彻底卸载工具 | winget |
| qbittorrent | qBittorrent | 开源 BT / 磁力下载 | winget |
| motrix | Motrix | 全能下载工具（HTTP / BT / 磁力） | winget |
| rufus | Rufus | U 盘启动盘制作 | winget |
| wiztree | WizTree | 磁盘空间分析（极速） | winget |
| ccleaner | CCleaner | 系统清理 / 优化 | winget |
| winmerge | WinMerge | 文件 / 文件夹对比合并 | winget |
| flow-launcher | Flow Launcher | 快速启动器 / 搜索 | winget |
| google-drive | Google Drive | Google 云端硬盘同步 | winget |
| dropbox | Dropbox | 云存储 / 文件同步 | winget |
| veracrypt | VeraCrypt | 磁盘 / 分区加密 | winget |
| bitwarden | Bitwarden | 开源密码管理器 | winget |
| keepassxc | KeePassXC | 本地密码库 | winget |
| wireshark | Wireshark | 网络协议抓包分析 | winget |
| sysinternals | Sysinternals Suite | 微软系统工具套件（Process Explorer 等） | winget |
| autohotkey | AutoHotkey | 热键与自动化脚本 | winget |
| ditto | Ditto | 剪贴板历史 | winget |
| quicklook | QuickLook | 空格键预览文件 | winget |
| rainmeter | Rainmeter | 桌面挂件 | winget |
| startallback | StartAllBack | 经典开始菜单与任务栏 | winget |
| explorerpatcher | ExplorerPatcher | 还原旧版任务栏 | winget |
| revo-uninstaller | Revo Uninstaller | 卸载并清理残留 | winget |
| nilesoft-shell | Nilesoft Shell | 自定义右键菜单 | winget |
| trafficmonitor | TrafficMonitor | 任务栏网速与占用 | winget |
| quark-cloud | 夸克网盘 | 网盘客户端 | winget |
| localsend | LocalSend | 局域网互传文件 | winget |
| syncthing | Syncthing | 点对点文件同步 | winget |
| peazip | PeaZip | 开源压缩工具 | winget |
| teracopy | TeraCopy | 带校验的快速复制 | winget |
| etcher | balenaEtcher | 镜像写入 U 盘 | winget |
| ventoy | Ventoy | 多系统启动盘 | winget |
| greenshot | Greenshot | 开源截图标注 | winget |
| pixpin | PixPin | 截图、贴图与长截图 | winget |
| listary | Listary | 文件搜索与快速启动 | winget |
| quicker | Quicker | 鼠标快捷动作 | winget |
| translucenttb | TranslucentTB | 任务栏透明 | winget |
| eartrumpet | EarTrumpet | 按应用调音量 | winget |
| flux | f.lux | 按时间调节色温 | winget |
| ultraviewer | UltraViewer | 远程协助 | winget |
| windirstat | WinDirStat | 磁盘占用分析 | winget |
| spacesniffer | SpaceSniffer | 磁盘占用可视化 | winget |
| recuva | Recuva | 误删文件恢复 | winget |
| diskgenius | DiskGenius | 分区与数据恢复 | winget |
| 1password | 1Password | 密码管理（订阅） | winget |
| cryptomator | Cryptomator | 网盘文件加密 | winget |
| rustdesk | RustDesk | 开源远程桌面（选择 GitHub 发布版下载） | github-release |
| tigervnc | TigerVNC Viewer | 开源 VNC 远程桌面查看器 | winget |
</details>

## 内置预设 Profile

| 预设 | 包含 | 典型场景 |
|---|---|---|
| `dev` | 固定清单：基础开发工具链、系统组件、VS Code 与 Windows 终端 | 精简开发工作站 |
| `full` | 固定清单：常用的主力机全套软件（不含扩充条目与 steam / epic） | 全功能主力机器 |
| `ai-station` | 固定清单：`dev` 的内容加本地与云端 AI 工具 | AI 推理 / 训练工作站 |

## 扩展 catalog

只需编辑 `catalog/catalog.json`，引擎无需修改。每条目示例：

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
