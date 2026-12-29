# 架构与从源码构建

给想看代码、自己构建的人。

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


## 构建与开发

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


## 第三方依赖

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
