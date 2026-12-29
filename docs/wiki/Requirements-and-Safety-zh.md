# 系统要求、安全和限制

装之前想确认的都在这里。

## 运行环境与系统要求

### 最低要求（运行 GUI / CLI）

| 项目 | 要求 |
|---|---|
| 操作系统 | Windows 10 1809（Build 17763）及以上 |
| 架构 | x64（仅 64 位） |
| 运行时依赖 | 单文件版和集成运行环境版**无**；`framework` 版需 .NET 10 桌面运行时 |
| 下载体积（v1.11.0） | `framework` 约 14 MB · `with-runtime` 约 115 MB · `singlefile` 约 139 MB |
| 数据位置 | 程序旁的 `data/`（设置、日志、报告）；目录不可写时改用 `%LOCALAPPDATA%\OwOWinDeployer` |

### 功能依赖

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

### 构建要求（仅开发者）

| 项目 | 要求 |
|---|---|
| SDK | [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) |
| IDE（可选） | Visual Studio 2022+ 或 VS Code + C# Dev Kit |
| 发布脚本 | PowerShell 7（`pwsh`）或 Windows PowerShell 5.1 |

## 被 Windows 拦截 / 提示「未知发布者」怎么办

本程序目前**未做代码签名**，属于「自动装软件」类工具，Windows SmartScreen / Defender 可能拦截或提示「未知发布者」。**这不是病毒**（源码与构建流水线全部公开）。

| 情况 | 处理方式 |
|---|---|
| SmartScreen 蓝色弹窗 | 点「更多信息 → 仍要运行」 |
| 优先下载 ZIP 版 | 解压后运行文件夹内 `OwOWinDeployer.exe`，比单文件版触发杀软的概率低 |
| Defender 删除 / 隔离 | 「Windows 安全中心 → 病毒和威胁防护 → 保护历史记录」恢复文件；可在 [Microsoft 误报提交](https://www.microsoft.com/wdsi/filesubmission) 报告 |
| 彻底解决（开发者） | 配置仓库 Secrets：`SIGN_PFX_BASE64` + `SIGN_PFX_PASSWORD`，Release CI 已内置 Authenticode 签名步骤 |

## 使用场景

第一次打开时，应用会问你打算用它做什么，然后带你走一遍主要页面。后一级包含前一级，随时可以在「设置 → 常规 → 使用场景」里改。

| 场景 | 增加的页面 | 增加的软件分类 |
|---|---|---|
| 日常使用（默认） | 软件安装中心、备份与恢复、运行进度、系统概览、快速启动、宠物小窝、打字测速、AI 额度、日志、关于、设置 | 系统依赖、办公 / 通讯、媒体、游戏平台 |
| 系统维护 | 能效管理、系统维护、磁盘清理、进程管理、启动项、环境变量、系统调优、我的设备、剪贴板同步、SSH 与远程部署、Hosts 映射、网络工具、字符串工具 | 实用工具、硬件监控、浏览器 |
| 开发与运维 | 终端、远程桌面、服务配置、FTP 传输、批量部署、Cloudflare DDNS、WSL、高级工具 | 其余全部 |

没显示的页面仍可用 `Ctrl+K` 搜到：应用先说明用途和风险，可以只打开这一次，或切换场景。场景只决定显示什么，不改变账户权限。升级后保持原来看到的内容（开着开发人员模式的记为“开发与运维”）。

## 安全说明

- **SSH 私钥**：每台设备独立生成，绝不写入 `configs/` 仓库
- **配置脱敏**：导出时自动识别并删除 token、password、api_key、secret 等字段，可在「设置 → 隐私与数据」自定义
- **注册表操作**：系统调优页面所有改动均可在同一页面**一键复原**
- **UAC 提权**：仅在需要时（SFC / DISM / 系统级 PATH 写入）发起，不长期持有管理员权限

## 已知限制

- `mingw` / `mingw-builds` 要在界面里选择编译版后下载，命令行无法直接安装
- ConPTY 终端功能需要 Windows 10 Build 17763+，更旧系统终端页面不可用
- `manual` 条目需要到官网手动下载；`github-release` 条目要在界面里选版本
- 发行版未做代码签名；OwO! Host 首次安装只核对 SHA-256，不验证发行签名
