# 安装与首次使用

## 系统要求

Windows 10 1809（17763）及以上，x64。安装软件依赖 winget（“应用安装程序”），旧系统需从 [aka.ms/getwinget](https://aka.ms/getwinget) 安装。

## 下载

在[发行页](https://github.com/Tommy131/OwO-WinDeployer/releases/latest)下载一个 ZIP，解压后运行 `OwOWinDeployer.exe`。

| 包 | 适合 |
|---|---|
| `singlefile`（约 139 MB） | **推荐**：单个程序，免装 .NET |
| `with-runtime`（约 115 MB） | 多文件、免装 .NET，杀软误报更少 |
| `framework`（约 13 MB） | 已装 [.NET 10 桌面运行时](https://dotnet.microsoft.com/download/dotnet/10.0) |

也可以在全新设备上用一行命令引导（克隆仓库、下载程序并启动）：

```powershell
irm https://raw.githubusercontent.com/Tommy131/OwO-WinDeployer/main/bootstrap/bootstrap.ps1 | iex
```

程序没有代码签名。SmartScreen 弹出提示时选“更多信息 → 仍要运行”。

## 首次打开

程序会询问使用场景，然后带你简单导览。之后可在“设置 → 常规 → 使用场景”随时更改。

| 场景 | 增加的页面 | 增加的软件分类 |
|---|---|---|
| 日常使用（默认） | 安装中心、备份与恢复、运行进度、系统概览、快速启动、宠物小窝、打字测速、AI 额度、日志、关于、设置 | 系统依赖、办公、媒体、游戏 |
| 系统维护 | 能效管理、系统维护、磁盘清理、进程、启动项、环境变量、系统调优、Hosts、网络与字符串工具 | 实用工具、硬件监控、浏览器 |
| 开发与运维 | 终端、远程桌面、服务配置、FTP、我的设备、剪贴板同步、Cloudflare DDNS、WSL、高级工具 | 其余全部 |

使用场景只决定显示什么，不改变你的系统权限。超出当前场景的页面仍可用 `Ctrl+K` 找到。

## 界面风格

有两套功能完全相同的界面：经典（默认）和清透（玻璃侧栏、大圆角、胶囊按钮）。在“设置 → 外观 → 界面风格”里切换，立即生效；也可以按 `Ctrl+K` 搜“切换界面风格”。两套都支持浅色与深色。

## 数据放在哪

设置、日志和报告保存在程序旁的 `data/` 目录；该目录不可写时改用 `%LOCALAPPDATA%\OwOWinDeployer`。升级时保留 `data/` 即可。

下一步：[软件安装中心](Install-Center-zh)

## 触屏
用手指滑动页面；长按代替右键，没有菜单的按钮会显示说明。改用鼠标后，界面恢复原样。
