<p align="center"><img src="assets/branding/app-icon.svg" width="112" alt="OwO! Win Deployer"></p>

# OwO! Win Deployer (owo-win-deployer)

> [!NOTE]
> 使用过程中遇到问题，请直接提交 [Issue](../../issues)。本项目不处理任何不受信任的 Pull Request。

---

一键在新电脑上**复刻 Windows 开发环境、应用与个人配置**，同时提供内置的系统管理、终端、FTP 和 Cloudflare DDNS 工具。两台电脑在局域网内配对后，还能共享剪贴板、互传文件、共用一套键盘和鼠标，桌宠也会跟着你换电脑。

支持中文 / English / Deutsch 运行时切换。使用手册见 [Wiki](https://github.com/Tommy131/OwO-WinDeployer/wiki)，设计文档见 [`docs/DESIGN.md`](docs/DESIGN.md)，版本变化见 [`docs/CHANGELOG.md`](docs/CHANGELOG.md)。

> **当前版本：v2.0.0** &nbsp;|&nbsp; 🌐 [English README](README.md)

## 目录

- [界面预览](#界面预览-screenshots)
- [功能概览](#功能概览)
  - [多语言支持](#多语言支持v120)
  - [Cloudflare DDNS](#cloudflare-ddns-管理开发与运维)
  - [安全加固](#安全加固v121)
- [项目架构](#项目架构)
- [快速开始](#快速开始)
- [构建与开发](#构建与开发需要-net-sdk-10)
- [CLI 命令参考](#cli-命令参考)
- [软件目录](#软件目录-catalog)
- [使用须知](#使用须知)
- [版权许可](#版权许可-license)

---

## 界面预览 Screenshots

> ▶ [观看演示视频](https://service.owoserver.com/products/deployer)（中文，6 分 48 秒；录制于 v1.8.0，使用清透界面）。下面的截图是 v2.1.0 的清透界面（默认仍是经典界面，在「设置 → 外观」里切换）。截图与视频均使用演示数据。

| 软件安装中心（分类卡片 · 搜索 · 勾选安装） | 运行进度（实时下载 / 安装日志） |
| :---: | :---: |
| ![软件安装中心](assets/images/zh/install-center.webp) | ![运行进度](assets/images/zh/progress.webp) |
| **备份与恢复（选好要带走的设置，在另一台电脑还原）** | **内置终端与命令行（先看计划再执行）** |
| ![备份与恢复](assets/images/zh/backup.webp) | ![内置终端与命令行](assets/images/zh/terminal.webp) |
| **FTP 客户端（双栏 · 实时速度与剩余时间）** | **网络工具（Ping · 性能 · 站点 · 端口扫描）** |
| ![FTP 客户端](assets/images/zh/ftp.webp) | ![网络工具](assets/images/zh/network-tools.webp) |
| **磁盘清理（先扫描、再勾选、确认后删除）** | **桌面宠物与打字测速** |
| ![磁盘清理](assets/images/zh/disk-cleanup.webp) | ![桌面宠物与打字测速](assets/images/zh/desktop-pet.webp) |
| **宠物小窝（每只都有自己的家 · 日记 · 零食仓库）** | **SFTP / FTPS 连接（保存的分组 · 可选私钥登录）** |
| ![宠物小窝](assets/images/zh/pet-house.webp) | ![SFTP 与 FTPS 连接](assets/images/zh/sftp.webp) |

---

## 功能概览

所有里程碑均已完成：

| 里程碑 | 核心内容 | 状态 |
|:---:|---|:---:|
| M1 | 安装引擎（winget / portable / git / conda / vscode-ext / script）+ 幂等检测 + 路径变量 + CLI | ✅ |
| M2 | 配置套用 / 采集 + 导出脱敏 + 环境变量管理 + SSH 每台独立生成 | ✅ |
| M3 | WPF 软件安装中心（图标卡片逐项勾选）+ 实时进度 + 配置 / 导出页面 | ✅ |
| M4 | 自包含单文件发布 + Release CI + 多机同步（sync / save）+ 版本锁定 | ✅ |
| M5 | 系统管理与专业工具（终端 · FTP · 进程 · 服务 · 概览 · 维护 · WSL · 调优）+ 使用场景 | ✅ |
| M6 | 局域网设备配对与自动重连、剪贴板同步、宠物跟着你走、一起听歌 | ✅ |

### 软件安装中心（M1 · M3）

- **358 个软件**（15 类别）以图标卡片展示，逐项勾选或整组选择
- **搜索**过滤 + **预设 Profile** 一键切换（`dev` / `full` / `ai-station`）
- **安装方式**：winget · winget-bundle · portable · git · conda · vscode-ext · exe · script · github-release · github-setup · local · manual
- **幂等安装**：检测已装则自动跳过，支持 dry-run 预演
- 右键菜单：安装 / 卸载 / 启动 / 停止 / 重启 / 更新 / 查看日志
- **平铺 / 列表**两种显示方式，记住上次选择
- **更新检测**：按实际安装的包匹配 `winget upgrade`，可更新的软件会标出来
- **OwO! Host 一键部署**：下载最新发行版、校验 SHA-256 后运行它自带的安装命令
- 实时进度：下载速度、ETA、单项状态、滚动日志尾；可以跳过单个软件、重试失败项，中断后可以继续
- **卸载只删这个软件自己的文件**：要删的配置先列出来，删掉的进回收站

### 备份与恢复（M2）

- **三步引导**：只列出本机装了的软件（编辑器、终端、开发环境、常用工具、Claude Code / Codex / Antigravity），也可添加任意文件和文件夹
- 打成一个备份包，在另一台电脑上先预览再恢复，可撤销
- 应用自己的设置、宠物和连接也可以备份
- 密钥和密码默认打码（保留目标电脑原值），AI Agent 登录凭据永不备份
- SSH 密钥**每台设备独立生成**（ed25519），支持一键登记到 GitHub
- 命令行 `export` / `apply-config` 仍可用 `configs/` 目录管理配置

### 多机同步（M4）

- `catalog/lock.json` 锁定版本，跨机可复现
- `git pull` → 套用配置 + 显示安装计划（`sync` 命令）
- 主机名 → 预设映射（`catalog/hosts.json`），多机自动识别角色
- 迁移工具包：一键打包 configs + 软件清单，迁移到新机器

### 终端（M5）

- **ConPTY 伪控制台**：完整支持 PowerShell / cmd / ssh / vim 等交互式程序与密码输入
- **VT100/ANSI 模拟器**：16 色 / 256 色 / 24 位真彩色，滚动缓冲 5000 行
- **多会话**：标签式多终端，内置 Shell 目录（可配置 PowerShell / cmd / WSL 等），会话可命名编辑
- **视觉特效**：Hacker-FX（绿磷光 · 辉光 · 扫描线）+ CodeRain 数字雨，可在设置中独立切换并持久化
- Shell 切换、调整终端尺寸（自动通知 PTY resize）；关闭前确认弹窗防止误关

### 网络与开发工具（系统维护）

- **Hosts 映射**：分组、备注、逐条开关与自动备份；只在写入时请求管理员授权
- **远程桌面**：保存 Windows、Ubuntu GNOME、xrdp/KDE 和 VNC 连接，RDP 可共享硬盘（开发与运维）
- **网络工具**：Ping、TCP/UDP 性能、站点检测与并发端口扫描
- **字符串工具**：Base64、URL、JSON、UUID、哈希与密码生成

### FTP 服务器 & 客户端（M5）

- **自托管 FTP/FTPS 服务器**：自定义端口、主被动模式、TLS 加密、并发数限制
- **用户 / 权限组管理**：精细化读写权限，MLSD 权限位预告知客户端（自动禁用无权限操作）
- **挂载多个文件夹**：每个用户或分组可以用别名共享更多文件夹，也可以设为只读
- **自动签发 TLS 证书**（自签名 X.509 RSA 2048-bit，无需手动 openssl）
- **SFTP / FTPS / FTP 客户端**：左右两侧都可切换为本机或任意已连接的服务器；文件和文件夹可从资源管理器拖入，也可在两侧之间拖动
- **多服务器同时连接**：上传、下载与服务器互传共用一个队列；互传经内存流式中转，不占用本地磁盘
- **多选批量传输**：Ctrl/Shift 多选文件夹与文件，批量上传 / 下载 / 删除；资源管理器风格右键保持多选
- **断点续传与同名比较**：中断的文件接着传；已有同名文件时比较大小和时间，逐个决定
- **实时传输速度 + ETA**：预扫描总大小，每 0.5 秒采样刷新进度
- **连接弹窗**：打开、新建、保存、删除连接都在独立窗口里完成，不占用文件列表；保存的密码经 DPAPI 加密
- **连接分组**：拖动移动或排序，按住 Ctrl 拖动复制，可连同登录信息克隆连接
- **SFTP 登录**：支持密码或私钥文件（OpenSSH、PEM、PuTTY 格式）；首次连接需确认主机密钥，之后变化会提醒
- **FTPS 证书信任锁定（TOFU）**：首次连接记录证书 SHA-256 指纹（`ftp_trust.json`），后续证书变更（MITM 迹象）自动拒绝；自签名证书照常工作
- 15 秒连接 / TLS 超时保护；配置持久化（端口 / TLS / 编码 / 限速等）

### 我的设备（M6）

- 两台电脑在局域网内用六位码配对。可以从发现列表选择，也能手动输入对方的 IP 地址。配对后通过 TLS 自动重连，每项功能都要在两台电脑上开启。
- **剪贴板同步**可双向共享文本和图片，支持预览、复制、手动添加文本和跨设备逐条删除。清空视图只影响本机。自动镜像到 Windows 剪贴板和历史落盘默认关闭。
- **宠物跟着你走**：两台电脑养同一只桌宠。你在哪台打字，它就飞、钻地道或爬到哪台；也可以从右键菜单派它过去，或用鼠标拖过屏幕边缘。换宠物、名字、日记和习惯两边一致，断线期间各自的进度会自动合并。
- **一起听歌**让桌宠跟着另一台电脑的音乐跳舞，并告诉你在放哪首歌。发送节拍、速度、情绪、能量、歌名和歌手，不发送声音。
- **互传文件**：拖放、粘贴，或从 FTP 客户端发送。断线后接着传，传完核对内容，不覆盖已有文件。
- **键鼠共享**：鼠标推过屏幕边缘就能操作另一台，不需要别的软件。快速按三次 Esc 或按 Ctrl+Alt+F12 返回本机。
- **打字同步**：在一台上打字，另一台实时显示。默认关闭，经过加密，不发送密码框、密码管理器、终端里的内容和粘贴的文字。
- 原来使用剪贴板同步的用户需把两台电脑都升到 **2.0.0**，再到「我的设备」配对一次。

### 进程管理（M5）

- **按软件分组树状视图**：CPU / 内存实时显示
- 支持过滤、批量操作（启动 / 杀进程 / 重启）
- 从运行中进程提取图标，分组归类

### 系统概览（M5）

- CPU · 内存 · 磁盘 · 电池 · Windows 激活状态一览
- **SMART 全面增强**：内置捆绑 `smartctl`（随安装包附带），支持内部 NVMe / SATA 及外部 USB 硬盘健康读取；自动识别 ASMedia / JMicron / Realtek USB 桥接芯片；NVMe 健康日志 + ATA 属性详细表；SMART 权限不足时提示 Admin 重启
- 磁盘类型徽章识别：NVMe / SSD / HDD / USB
- **USB 设备安全弹出**：每个可移动磁盘卡片附弹出按钮；弹出被系统拒绝时提供强制弹出（先卸载卷再重试），成功后立即从页面移除该卡片
- 一键导出本机软件清单（CSV / HTML / JSON）

### 系统维护（M5）

- **修复工具**：一键 SFC · DISM /RestoreHealth · chkdsk（按需 UAC 提权）
- **网络重置**：重置 TCP/IP 栈 · Winsock · DNS 缓存
- **图标缓存重建**
- **事件速诊**：最近 7 天严重 / 错误事件摘要

### 磁盘清理（系统维护）

- **缓存与残留**：Windows 临时文件与更新缓存、回收站、浏览器与编辑器缓存、npm / pip / NuGet / Gradle / Cargo / Go 等开发缓存、Claude Code / Codex / Gemini CLI 的日志与历史、模型与自动化浏览器缓存
- **项目构建产物**：扫描任意文件夹或整个盘，列出 `node_modules`、`.venv`、`bin/obj`、`target`、`dist` 等，以及编码 Agent 留下的 git worktree
- 先扫描、后勾选、确认后删除；默认只勾选会自动重建的缓存。git 跟踪的文件、有未提交改动的 worktree、目录链接指向的内容不会被删除

### WSL（M5 · 开发与运维）

- 发行版列表 · 在线安装 · 设为默认 · 启动 / 停止
- 导出备份（TAR）· 卸载发行版 · 卸载 WSL

### 系统调优（M5 · 系统维护）

- 可逆注册表调整，实时读取当前状态，一键开关：
  - 显示文件扩展名 / 显示隐藏文件
  - 深色 / 浅色模式
  - 经典右键菜单（Win11）
  - 关闭遥测 · 其他常用 Explorer 选项

### 服务管理（M5）

- Windows 服务启动类型配置（自动 / 手动 / 禁用）
- 启动 · 停止 · 重启 · 状态实时监控

### 启动项管理（M5）

- 读写注册表 `Run` / `RunOnce`（HKCU + HKLM）
- 启用 / 禁用，审计记录

### 高级工具（M5 · 开发与运维）

- 环境体检（PATH 重复 / 失效 · `*_HOME` 变量验证）
- catalog 校验（CI 友好，异常退出码 1）
- 生成 `lock.json`（版本快照）
- 导出 `winget configure` DSC YAML（供 Intune / GPO / SCCM）
- 离线部署包（预下载 + 打包）
- 迁移工具包导出 / 还原

### 界面与桌面组件

- **全局搜索**：按 `Ctrl+K` 打开任意页面、工具或软件
- **可收起侧栏与状态栏**：给页面留出更多空间，在任何页面都能看到运行中的任务
- **桌面宠物**：猫头鹰、两只虎皮鹦鹉、仓鼠和小橘猫，跟着你打字、随音乐跳舞，可以拎起来、喂零食和抚摸，并显示 Caps / Num / Scroll 锁定状态；不保存按键和声音。它们有 20 级亲密度，会做梦、出门、写日记，认得自己喜欢的歌，每天有小任务，还能提醒你早点睡。每只都有自己的家，装饰会慢慢多起来。也可以[自己做一只](docs/wiki/Desktop-Pet-zh.md)分享给大家
- **打字测速**：中文、英文、德文的速度与正确率测试
- **AI 额度**：查看 Claude Code、Codex、Antigravity、DeepSeek、Kimi、OpenRouter 账号的剩余额度，按剩余百分比显示绿 / 黄 / 红；可以让桌宠盯着，快不够时告诉你哪个账号、还剩多少、多久重置
- **快速启动**：自定义应用、文件、网站和命令清单，一键打开，另有桌面小组件
- **服务配置**：管理 nginx / Apache / Tomcat 的配置与虚拟主机
- **能效管理与环境变量**：切换电源计划，编辑用户和系统环境变量
- **桌面组件与告警**：音频波形组件、硬件温度监控与语音告警
- **在线更新**：应用可检测并安装自己的新版本

### 系统托盘（M5）

- 最小化到托盘后台运行，不占任务栏
- 托盘右键快捷菜单：一键启动 / 停止 / 重启 FTP 服务器，显示缓存的服务运行状态（异步探测）
- 快速导航到主窗口各功能页

### 应用稳定性

- **全局崩溃处理器**：捕获 UI 线程、AppDomain 及 Task 中的未处理异常，写入 `crash.log` 并弹出错误对话框，确保程序不无故退出到桌面

### 设置与外观

- 两套界面风格：经典（默认，参考 Windows 11）与清透（参考 macOS），一键互换，立即生效
- 侧栏顶部的头像和昵称，只存在本机
- 浅色 / 深色主题，实时切换
- 路径变量配置（`${DevRoot}` / `${ToolsDir}`）
- 配置仓库地址、镜像源
- 脱敏关键词自定义
- **语言切换**：在设置页即时切换界面语言（中文 / English / Deutsch），无需重启
- **使用场景**：选择显示哪些页面和软件分类，可重看新手导览（见[使用场景](#使用场景)）

### 多语言支持（v1.2.0+）

- **运行时切换**：中文 / English / Deutsch，无需重启，所有界面文本立即生效
- **首次启动跟随系统语言**（简体中文 / 德语 → 自动选中，其余默认英文）
- **CLI 支持**：`--lang zh/en/de` 参数 或 `WINDEPLOY_LANG` 环境变量
- 软件目录摘要（`catalog/i18n/{en,de}.json`）已提供英/德翻译；3,100+ 个界面文案键 × 3 语言
- 确认弹窗按钮随语言变化（不再固定显示 Windows 系统语言的 OK/Cancel）
- `scripts/check-i18n.ps1` 校验三语键集与占位符完全一致

### Cloudflare DDNS 管理（开发与运维）

- 使用 Cloudflare API Token 管理 DNS 记录（A / AAAA / CNAME / MX / TXT 等）
- **自动 DDNS**：定时探测本机公网 IP，IP 变化时自动更新指定 A 记录，适合家庭宽带动态 IP 场景
- 支持多域 / 多记录，支持代理模式（橙色云）开关
- 配置（Token · Zone · 记录）本地加密持久化；托盘菜单显示 DDNS 状态

### 安全加固（v1.2.1）

- **FTPS 信任锁定（TOFU）**：首次连接记录证书指纹，后续指纹不匹配则拒绝并报警
- **WSL 命令注入防护**：所有 WSL 操作通过 `ArgumentList` 直接调用 `wsl.exe`（不经 cmd shell），发行版名称在严格白名单内验证
- **Web 服务器配置注入防护**：nginx / Apache 虚拟主机 `server_name` / 根目录 / 证书路径禁止包含 `;{}#"` 及换行符，防止指令注入
- **EXE 安装 SHA-256 校验**：catalog 提供 sha256 时验证安装包完整性，与 portable 安装器行为一致
- **事件内存泄漏修复**：瞬态 ViewModel（软件详情、服务详情）在导航离开时正确 Dispose，消除对静态 `CultureChanged` 事件的订阅泄漏

---

## 项目架构

```
OwO-WinDeployer/
├── src/
│   ├── OwOWinDeployer.Core/          # 纯库：安装引擎、配置同步、磁盘清理、多语言、数据模型
│   │   ├── Catalog/             # 清单读取、校验、路径变量
│   │   ├── Engine/              # 安装编排、检测、各安装方式、更新与卸载
│   │   ├── Config/              # 配置套用 / 采集 / 脱敏
│   │   ├── DiskClean/           # 缓存清单、项目构建产物扫描、安全删除
│   │   ├── Export/              # DSC 导出
│   │   ├── I18n/                # Localizer（内嵌 zh/en/de JSON）
│   │   └── Models/ · Net/ · Util/
│   ├── OwOWinDeployer.Cli/           # 命令行入口（薄包装）
│   ├── OwOWinDeployer.App/           # WPF GUI
│   │   ├── Views/ · ViewModels/ # 按功能分子文件夹（文件夹名 = 子命名空间）
│   │   ├── Services/            # 系统集成（Sys · Net · Software · Terminal · Ftp · Infra …）
│   │   └── Behaviors/
│   ├── OwOWinDeployer.Core.Tests/    # xUnit 测试
│   └── OwOWinDeployer.App.Tests/
├── catalog/
│   ├── catalog.json             # 软件主清单（358 条目）
│   ├── i18n/{en,de}.json        # 软件简介译文
│   ├── profiles/                # 安装预设（dev · full · ai-station）
│   └── hosts.example.json       # 主机名→预设映射模板
├── configs/                     # 配置仓库（个人数据默认被 .gitignore 排除）
├── assets/                      # 图标 · 截图
├── pets/                        # 大家投稿的桌宠（index.json）
├── tools/                       # 随附的 smartctl
├── bootstrap/bootstrap.ps1      # 裸机引导脚本
├── scripts/                     # build.ps1 · check-i18n.ps1 · check-version-sync.ps1 · preview.ps1
├── docs/                        # DESIGN.md（权威设计）· CHANGELOG.md · wiki/
├── .github/workflows/release.yml
└── OwOWinDeployer.sln
```

### 分层说明

| 层 | 项目 | 说明 |
|---|---|---|
| 引擎层 | `OwOWinDeployer.Core` | 纯 .NET 10 库，**不依赖注册表 / WMI**（CLI 和 GUI 均可调用） |
| CLI 层 | `OwOWinDeployer.Cli` | 薄包装，提供 16 条命令，适合脚本 / CI 场景 |
| GUI 层 | `OwOWinDeployer.App` | WPF MVVM，系统集成（WMI · ConPTY · P/Invoke）仅在此层 |

### 关键设计原则

- **数据 / 引擎分离**：`catalog.json` 只是数据，加软件只改 JSON 不动引擎
- **幂等安装**：先检测再安装，重复运行安全
- **路径变量化**：`${DevRoot}` / `${ToolsDir}` 首次设定，跨机通用
- **安全优先**：SSH 私钥每台独立生成永不入库；导出 token / 密钥自动脱敏
- **使用场景**：注册表、WSL 等高级页面默认不显示，选了包含它们的场景才出现

---

## 快速开始

### 裸机引导（目标机无需预装 .NET）

```powershell
irm https://raw.githubusercontent.com/Tommy131/OwO-WinDeployer/main/bootstrap/bootstrap.ps1 | iex
```

脚本会确认 winget 和 git 可用，把仓库克隆到本机，下载最新版 `OwOWinDeployer.exe` 并启动。

### 直接下载

前往 [Releases](../../releases) 页面下载一个 ZIP，解压后运行 `OwOWinDeployer.exe`：

| 文件 | 内容 | 免装 .NET |
|---|---|:---:|
| `OwO-Win-Deployer-v<版本>-win-x64-singlefile.zip` | **推荐**：单个 GUI 程序 + 数据目录，命令行为 `owowindeployer-cli.exe` / `owodeploy.exe` | ✅ |
| `…-win-x64-with-runtime.zip` | 多文件、自带运行库，命令行在 `cli/` 下；杀软误报更少 | ✅ |
| `…-win-x64-framework.zip` | 体积最小，需先装 [.NET 10 桌面运行时](https://dotnet.microsoft.com/download/dotnet/10.0) | ❌ |

发行页上单独的 `OwOWinDeployer.exe` 不带 `catalog/` 等数据目录，是给上面的引导脚本用的。

---

## 构建与开发（需要 .NET SDK 10）

```powershell
# 构建整个解决方案
dotnet build OwOWinDeployer.sln

# 运行 GUI（软件安装中心）
dotnet run --project src/OwOWinDeployer.App

# 运行 CLI
dotnet run --project src/OwOWinDeployer.Cli -- list
dotnet run --project src/OwOWinDeployer.Cli -- plan  --profile dev
dotnet run --project src/OwOWinDeployer.Cli -- apply --profile dev --yes
```

### 构建发行包（本地执行，形态与发布 CI 一致）

```powershell
powershell -ExecutionPolicy Bypass -File scripts/build.ps1
# 会先询问要构建哪种形态（默认仅 framework 纯 App 版）。每种形态打成 build/ 下一个 ZIP
# （含 GUI + CLI + catalog/configs/assets/tools）；打包后自动删除中间文件夹，不留残留：
#   OwO-Win-Deployer-v<版本>-win-x64-framework.zip     （纯 App：依赖框架、体积最小，需装 .NET 10 桌面运行时）
#   OwO-Win-Deployer-v<版本>-win-x64-singlefile.zip    （单文件：自包含、单个 OwOWinDeployer.exe）
#   OwO-Win-Deployer-v<版本>-win-x64-with-runtime.zip  （集成运行环境：自包含、多文件，目标机免装 .NET）
# 其中 singlefile 形态会额外在 build/OwOWinDeployer.exe 留一份可直接运行的单文件。

# 用 -Variant 跳过询问（framework | singlefile | with-runtime | all）：
powershell -ExecutionPolicy Bypass -File scripts/build.ps1 -Variant all
powershell -ExecutionPolicy Bypass -File scripts/build.ps1 -Variant singlefile -Run   # 构建后启动
```

推送 `v*` tag 后，`.github/workflows/release.yml` 自动构建并挂到 GitHub Release。

---

## CLI 命令参考

```
owowindeployer <命令> [选项]
# 或使用更短的别名：
owodeploy <命令> [选项]
```

| 命令 | 说明 |
|---|---|
| `list` | 列出 catalog 全部软件（可加 `--category` 筛选） |
| `plan` | 显示安装 / 已装计划（不执行，dry-run） |
| `apply` | 执行安装（`--silent` 无人值守 · `--locked` 按 lock.json 钉版本 · `--log <文件>` 落日志） |
| `apply-config` | 套用配置（VS Code / Git / env… 按 `applyWhen` 策略） |
| `export` | 采集本机配置回写仓库（自动脱敏 token / 密钥） |
| `ssh-setup [--register]` | 生成本机 ed25519 SSH 密钥并套用 ssh 配置（`--register` 自动登记到 GitHub） |
| `sync` | `git pull` → 套用配置 + 显示安装计划 |
| `save [--message m] [--push]` | 提交 configs 改动（`--push` 推送远程） |
| `doctor` | 环境体检：PATH 重复 / 失效、`*_HOME` 失效、已装但不在 PATH |
| `validate` | 校验 catalog.json（CI 友好，有错误时退出码 1） |
| `lock` | 采集已装版本写入 `catalog/lock.json`（跨机可复现） |
| `export-dsc [--out f]` | 导出为 `winget configure` DSC YAML，供 Intune / GPO / SCCM 无人值守 |
| `inventory [--format csv\|json\|html] [--out f]` | 导出本机已装软件清单 |
| `download-only [--out d]` | 仅预下载所选软件安装包（离线 / U 盘部署） |
| `migrate --export <目录> \| --import <目录>` | 迁移工具包导出 / 还原（configs + 软件清单） |
| `hash [--all] [--write]` | 下载便携安装包并计算 SHA-256（`--write` 写回 catalog.json） |

### 常用选项

| 选项 | 说明 |
|---|---|
| `--profile <名称>` | 指定预设（`dev` / `full` / `ai-station`） |
| `--only <id,…>` | 只处理这些软件 |
| `--category <类别>` | 只处理该类别 |
| `--all` | 处理全部软件 |
| `--yes` | 跳过确认提示 |
| `--silent` | 无人值守：`apply` 时等同 `--yes`，并关闭彩色输出 |
| `--locked` | 按 `lock.json` 中的固定版本安装 |
| `--log <文件>` | 输出同时写入日志文件 |
| `--catalog <路径>` | 指定 `catalog.json` |
| `--lang zh\|en\|de` | 指定输出语言 |

---

## 软件目录 Catalog

`catalog/catalog.json` 包含 **358 个软件条目**，覆盖 15 个类别。标注 `★` 的条目在 `dev` / `full` 预设中默认选中。

### 安装方式分布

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

### 完整软件列表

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

### 内置预设 Profile

| 预设 | 包含 | 典型场景 |
|---|---|---|
| `dev` | 固定清单：基础开发工具链、系统组件、VS Code 与 Windows 终端 | 精简开发工作站 |
| `full` | 固定清单：常用的主力机全套软件（不含扩充条目与 steam / epic） | 全功能主力机器 |
| `ai-station` | 固定清单：`dev` 的内容加本地与云端 AI 工具 | AI 推理 / 训练工作站 |

### 扩展 catalog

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

---

## 使用须知

### 运行环境与系统要求

#### 最低要求（运行 GUI / CLI）

| 项目 | 要求 |
|---|---|
| 操作系统 | Windows 10 1809（Build 17763）及以上 |
| 架构 | x64（仅 64 位） |
| 运行时依赖 | 单文件版和集成运行环境版**无**；`framework` 版需 .NET 10 桌面运行时 |
| 下载体积（v1.11.0） | `framework` 约 14 MB · `with-runtime` 约 115 MB · `singlefile` 约 139 MB |
| 数据位置 | 程序旁的 `data/`（设置、日志、报告）；目录不可写时改用 `%LOCALAPPDATA%\OwOWinDeployer` |

#### 功能依赖

| 功能 | 依赖 / 条件 |
|---|---|
| **winget 安装** | Windows 10 21H1+ 或手动安装 [App Installer](https://aka.ms/getwinget) |
| **ConPTY 终端** | Windows 10 Build 17763+（1809 Redstone 5，自动在旧版上禁用此页） |
| **WSL 管理** | 已启用 WSL 2（`wsl --install`），使用场景选“开发与运维” |
| **SSH 登记到 GitHub** | 已登录 `gh` CLI（`gh auth login`） |
| **conda 环境** | Miniconda / Anaconda 已安装并在 PATH 中 |
| **vscode-ext 安装** | VS Code 已安装（`code` 命令可用） |
| **SFC / DISM / chkdsk** | 管理员权限（程序按需弹出 UAC） |
| **SMART 详情（NVMe）** | 管理员权限（调用 NVMe 驱动 IOCTL） |
| **FTP TLS 自动证书** | 无额外依赖（程序内置 X.509 生成） |
| **DPAPI 凭据加密** | Windows 内置，无需额外依赖 |

#### 构建要求（仅开发者）

| 项目 | 要求 |
|---|---|
| SDK | [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) |
| IDE（可选） | Visual Studio 2022+ 或 VS Code + C# Dev Kit |
| 发布脚本 | PowerShell 7（`pwsh`）或 Windows PowerShell 5.1 |

### 被 Windows 拦截 / 提示「未知发布者」怎么办

本程序目前**未做代码签名**，属于「自动装软件」类工具，Windows SmartScreen / Defender 可能拦截或提示「未知发布者」。**这不是病毒**（源码与构建流水线全部公开）。

| 情况 | 处理方式 |
|---|---|
| SmartScreen 蓝色弹窗 | 点「更多信息 → 仍要运行」 |
| 优先下载 ZIP 版 | 解压后运行文件夹内 `OwOWinDeployer.exe`，比单文件版触发杀软的概率低 |
| Defender 删除 / 隔离 | 「Windows 安全中心 → 病毒和威胁防护 → 保护历史记录」恢复文件；可在 [Microsoft 误报提交](https://www.microsoft.com/wdsi/filesubmission) 报告 |
| 彻底解决（开发者） | 配置仓库 Secrets：`SIGN_PFX_BASE64` + `SIGN_PFX_PASSWORD`，Release CI 已内置 Authenticode 签名步骤 |

### 使用场景

第一次打开时，应用会问你打算用它做什么，然后带你走一遍主要页面。后一级包含前一级，随时可以在「设置 → 常规 → 使用场景」里改。

| 场景 | 增加的页面 | 增加的软件分类 |
|---|---|---|
| 日常使用（默认） | 软件安装中心、备份与恢复、运行进度、系统概览、快速启动、宠物小窝、打字测速、AI 额度、日志、关于、设置 | 系统依赖、办公 / 通讯、媒体、游戏平台 |
| 系统维护 | 能效管理、系统维护、磁盘清理、进程管理、启动项、环境变量、系统调优、我的设备、剪贴板同步、SSH 与远程部署、Hosts 映射、网络工具、字符串工具 | 实用工具、硬件监控、浏览器 |
| 开发与运维 | 终端、远程桌面、服务配置、FTP 传输、批量部署、Cloudflare DDNS、WSL、高级工具 | 其余全部 |

没显示的页面仍可用 `Ctrl+K` 搜到：应用先说明用途和风险，可以只打开这一次，或切换场景。场景只决定显示什么，不改变账户权限。升级后保持原来看到的内容（开着开发人员模式的记为“开发与运维”）。

### 安全说明

- **SSH 私钥**：每台设备独立生成，绝不写入 `configs/` 仓库
- **配置脱敏**：导出时自动识别并删除 token、password、api_key、secret 等字段，可在「设置 → 隐私与数据」自定义
- **注册表操作**：系统调优页面所有改动均可在同一页面**一键复原**
- **UAC 提权**：仅在需要时（SFC / DISM / 系统级 PATH 写入）发起，不长期持有管理员权限

### 已知限制

- `mingw` / `mingw-builds` 要在界面里选择编译版后下载，命令行无法直接安装
- ConPTY 终端功能需要 Windows 10 Build 17763+，更旧系统终端页面不可用
- `manual` 条目需要到官网手动下载；`github-release` 条目要在界面里选版本
- 发行版未做代码签名；OwO! Host 首次安装只核对 SHA-256，不验证发行签名

---

## 第三方依赖 Third-Party Dependencies

本软件基于以下开源库构建，向各库作者致谢——每个库均按其各自的许可协议使用。

| 库 | 版本 | 用途 | 许可 |
|---|---|---|---|
| [.NET 10 · WPF](https://dotnet.microsoft.com/) | 10.0 | 整个应用运行所依赖的应用框架与界面 | MIT |
| [NAudio](https://github.com/naudio/NAudio) | 2.2.1 | 用于桌面音频波形组件及桌宠节拍检测的音频采集与信号处理 | MIT |
| [AvalonEdit](https://github.com/icsharpcode/AvalonEdit) | 6.3.0.90 | 带行号与语法高亮的代码编辑器（服务配置编辑器） | MIT |
| [SSH.NET](https://github.com/sshnet/SSH.NET) | 2026.0.1 | SFTP 客户端的 SSH 协议实现（加密算法来自 BouncyCastle，MIT） | MIT |
| [BouncyCastle.Cryptography](https://github.com/bcgit/bc-csharp) | 2.7.0 | 我的设备与批量部署配对使用的 J-PAKE，SSH.NET 也使用此库 | MIT |
| [LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) | 0.9.4 | 硬件传感器（CPU/GPU 功耗、温度、负载），用于系统概览 / 温度监控 | MPL-2.0 / MIT |
| [System.Speech](https://www.nuget.org/packages/System.Speech) | 9.0.0 | 系统语音合成（TTS），用于硬件温度语音告警 | MIT |
| [Microsoft PowerToys](https://github.com/microsoft/PowerToys) | 可选 | 可从软件安装中心安装 | MIT |
| [smartmontools](https://www.smartmontools.org/)（`tools/smartctl.exe`） | 7.5 | 随附的独立程序，读取硬盘 SMART 信息 | GPL-2.0 |

---

## 版权许可 License

> **版本类型：社区版（Community）** —— 本开源版本**免费提供，仅限个人学习与研究使用**，禁止任何形式的商业用途；商业授权请联系作者（见下）。

本项目对外采用 **CC BY-NC-SA 4.0**（署名 - 非商业性使用 - 相同方式共享 4.0 国际）许可，完整条款见 [`LICENSE`](LICENSE)。

### 许可摘要

| 权利 | 说明 |
|---|---|
| **署名（BY）** | 使用须保留作者版权声明，并注明是否有改动 |
| **非商业（NC）** | 禁止将本项目或其衍生作品用于商业用途 |
| **相同方式共享（SA）** | 修改 / 二次开发后再发布，必须以相同许可证开源 |

### 允许的使用

- 个人学习、研究、非商业项目
- 在遵守上述三项条件的前提下复制、修改、再分发

### 禁止的使用

- 将本项目或其衍生版本用于任何商业产品、服务或盈利目的
- 以闭源方式发布基于本项目的修改版本
- 移除或篡改版权声明

### 作者特权

作者 **HanskiJay**（GitHub：**Tommy131**）为唯一版权持有人，**不受「非商业」限制约束**，保留包括商业使用与另行授权（双重许可）在内的全部权利。

**商业授权咨询**：hanskijay@owoblog.com · <https://service.owoserver.com>

---

Copyright © 2026 HanskiJay（GitHub：[Tommy131](https://github.com/Tommy131)） · <hanskijay@owoblog.com> · <https://hanskijay.dev/>
