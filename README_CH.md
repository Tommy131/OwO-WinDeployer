# <img src="assets/branding/app-icon.svg" alt="" width="40" align="center"> OwO! Win Deployer

[English](README.md) · **简体中文**

**换了新电脑，还是你那台。**

OwO! Win Deployer 帮你把一台 Windows 电脑从头装好：勾上要的软件，按一次；用惯的设置打个包带过去。旧电脑也不用收起来，两台可以共用一套键盘鼠标、剪贴板和桌宠。

![软件安装中心：勾好软件，右上角写着要装几项](assets/images/zh/install-center.webp)

**社区版**免费，仅限个人学习与研究使用，见[作者和许可](#作者和许可)。**当前版本：v2.2.0**，支持 64 位 Windows 10（1809）及以上，界面有中文、英文和德文。

[安装](#安装) · [五分钟上手](#五分钟上手) · [使用手册](https://github.com/Tommy131/OwO-WinDeployer/wiki) · [软件清单](https://github.com/Tommy131/OwO-WinDeployer/wiki/Software-List-zh) · [演示视频](https://service.owoserver.com/products/deployer)

## 特色功能

### 新电脑，一次装好

- **358 个软件，勾上就装**：微信、浏览器到开发工具链都有，装过的自动跳过，失败的可以重试。
- **设置一起搬走**：编辑器、终端、Git 这些软件的设置打成一个包，在新电脑上还原。覆盖之前先列出会改什么，改完还能撤销。
- **一次装很多台**：局域网里的几台电脑，可以在一台上统一安排安装。

![备份与恢复：选好要带走的设置](assets/images/zh/backup.webp)

### 两台电脑，像一台那样用

- **一套键盘鼠标**：把鼠标推过屏幕边，就到了另一台。
- **这边复制，那边粘贴**：文字、图片和文件都行，断线后接着传。
- **输一次六位码**，以后自动连。只在局域网里传，内容加密，每一项都能单独关。

![我的设备：两台电脑已连接，屏幕摆成桌上的样子](assets/images/zh/my-devices.webp)

### 会陪你干活的桌宠

猫头鹰、鹦鹉、仓鼠和小橘猫，跟着你打字，听歌会跳舞，有自己的家和日记。你换到另一台电脑，它就自己飞过去、钻地道或者爬过去。

![宠物小窝：虎皮鹦鹉和它的大鸟笼](assets/images/zh/pet-house.webp)

### 还有这些

| 功能 | 说明 |
| --- | --- |
| [磁盘清理](https://github.com/Tommy131/OwO-WinDeployer/wiki/System-Maintenance-zh) | 先扫描，再勾选，确认后才删。能找出 `node_modules`、`target` 这类构建产物 |
| [终端](https://github.com/Tommy131/OwO-WinDeployer/wiki/Developer-Tools-zh#终端) | 多标签，支持 PowerShell、cmd、WSL 和 ssh |
| [FTP 和 SFTP](https://github.com/Tommy131/OwO-WinDeployer/wiki/Developer-Tools-zh#ftp-服务端与客户端) | 双栏传文件，断点续传，也能把这台电脑变成服务器 |
| [系统维护](https://github.com/Tommy131/OwO-WinDeployer/wiki/System-Maintenance-zh) | 系统概览、硬盘健康、进程、启动项、环境变量、系统修复 |
| [AI 额度](https://github.com/Tommy131/OwO-WinDeployer/wiki/Developer-Tools-zh) | Claude Code、Codex 等还剩多少，快不够时桌宠提醒你 |
| [命令行](https://github.com/Tommy131/OwO-WinDeployer/wiki/CLI-zh) | 先看计划再执行，可以无人值守 |

全部功能见[功能详解](https://github.com/Tommy131/OwO-WinDeployer/wiki/Features-zh)。

<details>
<summary>更多截图</summary>

| 运行进度 | 终端 |
| :---: | :---: |
| ![运行进度](assets/images/zh/progress.webp) | ![终端](assets/images/zh/terminal.webp) |
| **FTP 传输** | **SFTP / FTP 连接** |
| ![FTP 传输](assets/images/zh/ftp.webp) | ![SFTP / FTP 连接](assets/images/zh/sftp.webp) |
| **网络工具** | **磁盘清理** |
| ![网络工具](assets/images/zh/network-tools.webp) | ![磁盘清理](assets/images/zh/disk-cleanup.webp) |
| **打字测速和桌宠** | |
| ![打字测速和桌宠](assets/images/zh/desktop-pet.webp) | |

</details>

截图用的是清透界面，内容都是编的。默认是经典界面，在“设置 → 外观”里切换。

## 安装

从[发布页](https://github.com/Tommy131/OwO-WinDeployer/releases/latest)下载一个 ZIP，解压后运行 `OwOWinDeployer.exe`：

| 文件名里有 | 适合 |
| --- | --- |
| `singlefile` | **推荐**，不用装 .NET |
| `with-runtime` | 不用装 .NET，被杀毒软件误报的情况更少 |
| `framework` | 体积最小，要先装 [.NET 10 桌面运行时](https://dotnet.microsoft.com/download/dotnet/10.0) |

全新的电脑也可以在 PowerShell 里运行一条命令，自动下载并打开：

```powershell
irm https://raw.githubusercontent.com/Tommy131/OwO-WinDeployer/main/bootstrap/bootstrap.ps1 | iex
```

Windows 第一次打开时会提醒来源不明，因为程序还没有买代码签名，点“更多信息 → 仍要运行”。被杀毒软件拦下时，见[怎么办](https://github.com/Tommy131/OwO-WinDeployer/wiki/Requirements-and-Safety-zh)。

## 五分钟上手

1. **选使用场景**：第一次打开时选“日常使用”“系统维护”或“开发与运维”，它只决定显示哪些页面，随时能改。
2. **装软件**：在“软件安装中心”勾上要的，按右上角的“安装 N 项”。
3. **带走设置**：在旧电脑的“备份与恢复”里选好内容，存成一个包；到新电脑上还原。
4. **连上另一台电脑**：两台都打开“我的设备”，一台显示六位码，另一台输入。
5. **找东西**：按 `Ctrl+K` 搜页面、软件和设置，“剪视频”“C 盘满了”这样的说法也能搜。

每一步的详细说明在[使用手册](https://github.com/Tommy131/OwO-WinDeployer/wiki/Getting-Started-zh)。

## 更多说明

| 想查什么 | 去哪里 |
| --- | --- |
| 怎么用，一步步来 | [使用手册](https://github.com/Tommy131/OwO-WinDeployer/wiki)、[常见问题](https://github.com/Tommy131/OwO-WinDeployer/wiki/FAQ-zh) |
| 每个页面能做什么 | [功能详解](https://github.com/Tommy131/OwO-WinDeployer/wiki/Features-zh) |
| 有哪些软件，怎么自己加 | [软件清单](https://github.com/Tommy131/OwO-WinDeployer/wiki/Software-List-zh) |
| 系统要求、安全、已知限制 | [系统要求、安全和限制](https://github.com/Tommy131/OwO-WinDeployer/wiki/Requirements-and-Safety-zh) |
| 自己做一只桌宠 | [桌面宠物](https://github.com/Tommy131/OwO-WinDeployer/wiki/Desktop-Pet-zh) |
| 从源码构建，用了哪些开源库 | [架构与从源码构建](https://github.com/Tommy131/OwO-WinDeployer/wiki/Building-zh) |
| 参与开发 | [设计](docs/DESIGN.md)、[更新日志](docs/CHANGELOG.md)、[开发约定](CLAUDE.md) |

## 作者和许可

由 HanskiJay（[Tommy131](https://github.com/Tommy131)）开发。遇到问题请[提 Issue](https://github.com/Tommy131/OwO-WinDeployer/issues)，不接受未经邀请的 Pull Request。喜欢的话，给个 star。

**社区版（Community）** 以 [CC BY-NC-SA 4.0](LICENSE) 发布，Copyright © 2026 HanskiJay。个人学习、研究和非商业项目可以使用、修改和分发，条件是：

- **保留署名**：保留版权声明，并注明有没有改动。
- **不能商用**：不能用于商业产品、服务或盈利；商业授权请联系 hanskijay@owoblog.com，或看[服务页](https://service.owoserver.com)。
- **同样的许可**：改过的版本要用同样的许可公开，不能做成闭源。

作者是唯一的版权持有人，不受“非商业”限制，保留商业使用和另行授权的全部权利。用到的开源库各有许可，见[第三方依赖](https://github.com/Tommy131/OwO-WinDeployer/wiki/Building-zh)。
