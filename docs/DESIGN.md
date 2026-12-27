# OwO! Win Deployer（owo-win-deployer）设计文档

> 一键在任意 Windows 设备上复刻你的开发环境、应用与个人配置。
>
> 对应版本：v1.11.0 · 更新：2026-12-27 · 仓库：`Tommy131/OwO-WinDeployer`（公开）
> 实现状态：M1 引擎 / M2 配置同步 / M3 GUI / M4 发布·多机同步 / M5 系统管理与专业工具 / M6 局域网剪贴板同步 **均已实现**（见 git 历史与 README）。

---

## 1. 项目概述

### 1.1 定位

一个 **Windows 环境复刻器**：在一台全新（或现有）设备上运行后，按你的选择自动安装开发工具链、应用软件，并同步个人配置（VS Code 设置、Git 配置、环境变量等），把"每台机器手动下载安装部署"的几小时压缩到一次点击 + 等待。

它**不只是安装器**——即便某个软件本次不安装，它的偏好配置也始终随仓库携带，等哪天装上即可一键套用。

### 1.2 痛点

- 多设备（工作站 / 笔记本 / 虚拟机）重复部署，每台都要逐个下载、安装、配 PATH、导扩展、调设置。
- 手动安装的便携工具（Node、MinGW、ffmpeg…）散落在固定路径，换机即失效。
- 配置（VS Code、Git、SSH host、环境变量）无统一管理，难以跨机一致。

### 1.3 核心理念

| 理念 | 含义 |
|---|---|
| 声明式 | 「装什么、怎么装、配什么」全部写在数据文件里，引擎只负责执行 |
| 幂等 | 已装则跳过，可反复运行、随时中断重来 |
| 可复现 | 便携包钉版本 + 校验；路径变量化，一份清单跨机通用 |
| 解耦 | 数据（清单 + 配置）与引擎分离；配置与是否安装分离 |
| 零依赖落地 | 目标机无需预装任何运行时即可启动 |
| 安全优先 | 私钥永不入库；敏感信息脱敏或排除 |

---

## 2. 核心需求

### 2.1 功能性需求（FR）

- **FR-1 逐项选择**：以「单个软件」为粒度勾选，类别仅用于分组，非整包安装（例：只装 Steam 客户端本体，不装游戏）。
- **FR-2 默认分层**：每项有默认状态——开发工具链 + 系统依赖默认预选（强制），个人类默认不选、安装前逐项询问。
- **FR-3 安装方式**：`winget` / `winget-bundle` / `portable`(下载解压+PATH) / `git`(克隆+PATH) / `exe`(下载后静默运行) / `local`(仓库自带或本地安装包) / `manual`(打开下载页) / `github-release`(从发行版选文件) / `github-setup`(发行版一键部署，§21) / `conda`(环境定义重建) / `vscode-ext`(批量扩展) / `script`(自定义后置)。
- **FR-4 配置同步（解耦）**：VS Code 设置+键位+扩展、Git 全局配置、SSH host/known_hosts、自定义环境变量 & PATH、应用偏好（如 LM Studio）。配置常驻仓库，与是否安装无关。
- **FR-5 导出 / 应用双模式**：`export` 扫描本机回写仓库；`apply` 在目标机复刻。
- **FR-6 Profile 预设**：dev / full / ai-station 等命名预设，选一个再在 GUI 微调。
- **FR-7 路径变量化**：清单中路径用 `${DevRoot}`、`${ToolsDir}` 等变量，首次运行设定一次。
- **FR-8 SSH 每台新生成**：生成 ed25519 新密钥，经 `gh` 自动登记 GitHub，其它服务器给出公钥登记清单。
- **FR-9 多机同步闭环**：A 机导出→push；B 机 pull→apply；GUI 提供「同步」入口。
- **FR-10 幂等重入 + 报告**：检测已装状态，结束给出安装/跳过/失败汇总，支持 dry-run。
- **FR-11 局域网剪贴板同步**：发现局域网内同样运行本应用的设备，经发起方提供的 PIN 配对后，端到端加密共享剪贴板内容（文本 + 图片）——双向同步、预览、集中管理（新增 / 删除即时同步）。社区版默认 2 台上限；传输层抽象，可扩展为经服务器中转以解除上限并跨网。详见 §15。
- **FR-12 FTP 后台传输队列**：客户端支持多文件并行上传/下载、大文件分段下载、目录流式扫描、单项/全部取消与后台队列预览；连接表单为独立弹窗。详见 §16。
- **FR-13 服务器互传**：在两台 FTP 或 SFTP 服务器之间流式复制文件与文件夹，不经本地磁盘。详见 §16.5。
- **FR-14 远程桌面**：保存 Ubuntu GNOME、Windows、xrdp/KDE（RDP）和 VNC 连接；RDP 优先使用支持 GDM handover 的 mstsc 并以 FreeRDP 兼容回退；密码进入 Windows 凭据管理器，避免每次重复填写。详见 §17。
- **FR-15 应用框架**：可收起的侧栏、跨页面的底部状态栏、`Ctrl+K` 全局搜索（页面、工具、软件）。详见 §18.1。
- **FR-16 网络工具**：Ping、TCP/UDP 性能测试、站点检测、端口扫描。详见 §18.2。
- **FR-17 键盘状态组件**：桌面悬浮显示 Caps / Num / Scroll 锁定状态，桌宠随打字节奏敲键盘；可选显示按键。详见 §18.3。
- **FR-18 打字测速**：中文、英文、德文的打字测试，以及键盘组件上的实时速度。详见 §18.4。
- **FR-19 桌宠面板**：右键点击键盘组件，搜索并打开应用的任意页面和功能；中间 6 个快捷方式可自定义。详见 §18.5。
- **FR-28 备份与恢复**：把软件设置和自选文件打包，在另一台电脑上预览后还原。详见 §8。
- **FR-20 AI 额度**：查看多个 AI 订阅和 API 账号的剩余额度。详见 §18.6。
- **FR-21 使用场景**：首次打开时选择使用场景，只显示对应的页面和软件分类，附简短导览；可随时更改。详见 §19。
- **FR-24 多种桌宠**：内置猫头鹰、两只虎皮鹦鹉、仓鼠和小猫；用户可用数据文件自制、导入和分享。详见 §18.7。
- **FR-25 听音乐**：电脑播放音乐时，桌宠按节拍跳舞，并按推测的情绪（欢快、激昂、平静、感伤、悲伤）换动作和台词。详见 §18.8。
- **FR-26 照顾桌宠**：拎起、喂食、喝水、抚摸；每只有自己的状态、亲密度、日记，和按物种食性配的零食柜。详见 §18.9。
- **FR-27 界面风格**：经典与清透两套界面，功能相同，随时即时切换。详见 §22。

### 2.2 非功能性需求（NFR）

- **NFR-1 裸机零依赖**：自包含单文件 exe，目标机免装 .NET。
- **NFR-2 跨设备可移植**：不假设 D 盘存在；所有机器相关路径变量化。
- **NFR-3 安全**：仓库公开，个人配置目录由 `.gitignore` 默认排除；SSH 私钥不入库；配置内 token/密码脱敏或排除。
- **NFR-4 可维护**：数据（catalog/configs）与引擎（Core）彻底分离，加新软件只改 JSON。
- **NFR-5 可观测**：结构化日志 + 人类可读汇总。
- **NFR-6 离线支持**：便携包可走 GitHub Release / 局域网离线包。
- **NFR-7 提权最小化**：需要管理员的操作集中，一次性提权（elevate-once）。
- **NFR-8 FTP 响应性**：浏览控制连接与传输连接隔离；文件和连接并发有界；客户端/服务端协议日志及连接列表合并刷新，数千文件传输不得阻塞 UI 或监听服务。
- **NFR-9 远程桌面凭据安全**：RDP 配置不得包含明文密码；连接元数据与 Windows Credential Manager 分离存储，站点删除时同步删除对应凭据。
- **NFR-10 按键隐私**：键盘组件默认关闭，开启前征得同意；仅在可见且未暂停时监听；写出文字的键默认只区分左中右和上下半区；按键不得保存、写入日志或发送到任何地方。
- **NFR-11 功能可达**：每个页面都有导航入口和视图模板，每个视图都被引用，由 `PageReachabilityTests` 校验。
- **NFR-12 AI 凭据**：不读取、复制或转发 Claude Code、Codex 等产品的登录凭据；用户填写的 API Key 以 DPAPI 加密保存，不写入日志，只发送给对应的服务。
- **NFR-13 桌宠文件不可执行**：桌宠文件只含图形、颜色和台词，不加载 XAML、脚本或程序集；大小、数量和坐标都有上限，按陌生人提供的内容处理。
- **NFR-14 声音隐私**：默认关闭；只读取系统输出，不使用麦克风；只保留约 8 秒的测量值，不保存、不记录、不上传声音。

---

## 3. 范围边界

| 纳入 ✅ | 排除 ❌ |
|---|---|
| 开发工具链、IDE、CLI 工具 | NVIDIA 驱动 / 显卡 App（交给厂商自更新） |
| 应用软件（AI / 办公 / 媒体 / 数据库 / API 等，逐项可选） | 硬件外设软件（罗技 / 雷蛇 / DroidCam 等） |
| 配置同步（VS Code / Git / SSH / env / 应用偏好） | ComfyUI 大模型（数十 GB，走现有 comfyui-deploy 单独同步） |
| conda **环境定义**（environment.yml，轻量重建） | conda **完整环境包**（大体积，不随仓库） |
| VC++ 运行库合集、火绒杀毒 | 游戏本体内容（仅装 Steam/Epic 客户端，游戏自行下载） |

---

## 4. 总体架构

```mermaid
flowchart TD
  SRC[源设备<br/>扫描·导出] -->|① export| REPO

  subgraph REPO[仓库 · Git / 离线包]
    CAT[软件目录<br/>catalog.json + profiles]
    CFG[配置仓库<br/>VS Code·Git·SSH·env·应用偏好]
  end

  REPO -->|② 读取清单/配置| APP

  subgraph APP[OwOWinDeployer · .NET 自包含单 exe]
    SEL[勾选层 / Profile]
    ENG[安装引擎 Core<br/>幂等·提权·日志]
    SEL --> ENG
  end

  ENG --> M1[winget] & M2[便携包] & M3[git·conda] & M4[VSCode扩展] & M5[配置应用·环境变量]
  M1 & M2 & M3 & M4 & M5 -->|③ 复刻| TGT[目标设备<br/>一键完成]

  REPO -. 引导 irm|iex / git clone .-> TGT
```

### 4.1 三段式

1. **数据层**：`catalog.json`（软件主清单）+ `profiles/`（预设）+ `configs/`（配置仓库）。唯一事实来源，纯数据。
2. **引擎层（OwOWinDeployer.Core）**：检测、各方式安装、环境变量/PATH、配置应用/导出、提权、日志。可被 GUI 与 CLI 复用。
3. **交互层**：WPF GUI（主）+ 可选 CLI（无人值守 / 引导阶段）。

### 4.2 三条数据流

- **Apply（部署）**：加载 catalog → 选择(profile/GUI) → 依赖排序 → 逐项 `detect → install → setEnv → applyConfig` → 汇总。
- **Export（采集）**：扫描本机 → 抓取已装软件版本与配置 → 回写 `catalog.json`/`configs/` → 提示 commit。
- **Sync（多机）**：`git pull` → apply 差异；`export` → `git push`。

---

## 5. 技术栈

| 层 | 选型 | 说明 |
|---|---|---|
| 语言 / 运行时 | **C# / .NET 10** | 本机已装 SDK 10 + VS 2026，原生 Windows 能力强 |
| GUI | **WPF** | 你选定；Windows 原生、成熟 |
| 发布形态 | `dotnet publish -r win-x64 --self-contained -p:PublishSingleFile=true` | **单文件自包含**，目标机免装运行时 |
| 数据格式 | **JSON**（`System.Text.Json`，允许注释/尾逗号） | .NET 原生零依赖，无需 YAML 第三方库 |
| 引导 | **PowerShell**（`bootstrap.ps1`，`irm｜iex`） | 裸机内置，负责装 git → 拉仓库 / 下 exe → 启动 |
| 外部命令依赖 | winget(App Installer)、git、conda(Miniconda)、`gh`、`code` | 引擎按需调用；缺失时引擎可自举安装（winget/git 优先） |
| 构建 / 发布 | GitHub Actions → GitHub Releases | 打 tag 自动出三个 ZIP（`framework` / `singlefile` / `with-runtime`）和单文件 exe |

### 5.1 解决方案结构

```
OwOWinDeployer.sln              仓库根
src/
├─ OwOWinDeployer.Core/         类库：模型、引擎、各安装方式、配置同步、磁盘清理、环境变量
├─ OwOWinDeployer.App/          WPF GUI（引用 Core）
├─ OwOWinDeployer.Cli/          无人值守 / 脚本用的薄命令行（引用 Core）
├─ OwOWinDeployer.Core.Tests/   xUnit
└─ OwOWinDeployer.App.Tests/    xUnit
```

> Core 为纯库，GUI 与 CLI 同源——便于先用 CLI 跑通引擎，再投入 GUI。

### 5.2 国际化（i18n · zh / en / de）

运行时可切换的多语言，复用 `ThemeManager` 已验证的 `DynamicResource` 即时刷新机制：

- **译文核心**：`OwOWinDeployer.Core.I18n.Localizer`（静态，Core/App/CLI 共享一份），从内嵌 JSON `I18n/Resources/<lang>/<area>.json`（按 area 拆分、加载时合并）读取扁平 `key → text`。`T(key)` / `Format(key, args…)`（位置式 `{0}`，InvariantCulture）；回退链 `当前语言 → en → key 本身`（缺键直接显示 key，便于发现遗漏）；`SetLanguage` 触发 `CultureChanged` 事件。
- **WPF 即时切换**：`LocalizationManager`（镜像 `ThemeManager`）把当前语言灌入 `Application.Current.Resources["S.<key>"]`，XAML 用 `{DynamicResource S.<key>}`；带参/动态文案走 VM 属性（`LocalizedObject` 基类订阅 `CultureChanged` 并在 UI 线程刷新）。
- **首启**：按 Windows UI 语言映射（de→de、zh→zh，其余→en），写入 `AppSettings.Language`；设置页可随时切换。CLI 用 `--lang` / `WINDEPLOY_LANG`。
- **数据层译文**：软件描述 `summary` 走磁盘侧车 `catalog/i18n/{en,de}.json`（id→译文，zh 用 catalog.json 原文），`CatalogLoader.ApplyLocalizedSummaries` 预载、`CatalogItem.SummaryFor(lang)` 解析。
- **边界**：①Core 中**匹配** winget/git 本地化 stdout 的中文字面量绝不本地化（已加 `// MATCHED:` 注释）；②AuditLog 正文保留中文作为诊断记录。
- **维护**：`scripts/check-i18n.ps1` 校验 en/zh/de 键集一致、占位符对齐、catalog 侧车 id 覆盖。

---

## 6. 数据模型

### 6.1 catalog.json（软件主清单）

```jsonc
{
  "schemaVersion": 1,
  "pathVars": { "DevRoot": "%USERPROFILE%/dev", "ToolsDir": "%LOCALAPPDATA%/tools" },
  "categories": ["dev","system","ide","server","ai","office","media","db-api","vm","games",
                 "browser","proxy","dict","hwmon","tools"],
  "items": [
    {
      "id": "git",
      "name": "Git",
      "category": "dev",
      "default": true,                       // 是否默认预选（强制层）
      "install": { "method": "winget", "id": "Git.Git" },
      "detect":  { "cmd": "git" }            // 幂等检测
    },
    {
      "id": "nodejs",
      "name": "Node.js 24",
      "category": "dev",
      "default": true,
      "install": {
        "method": "portable",
        "url": "https://nodejs.org/dist/v24.15.0/node-v24.15.0-win-x64.zip",
        "sha256": "…",
        "extractTo": "${ToolsDir}/nodejs",   // 路径变量
        "strip": 1,
        "path": ["${ToolsDir}/nodejs"]        // 追加到 PATH
      },
      "version": "24.15.0"                    // 便携包钉版本
    },
    {
      "id": "flutter",
      "name": "Flutter + Dart",
      "category": "dev",
      "default": false,                       // 可选层（移动开发）
      "install": {
        "method": "git",
        "repo": "https://github.com/flutter/flutter.git",
        "branch": "stable",
        "dest": "${DevRoot}/flutter",
        "path": ["${DevRoot}/flutter/bin"]
      }
    },
    {
      "id": "vcredist",
      "name": "VC++ 运行库合集",
      "category": "system",
      "default": true,
      "install": { "method": "winget-bundle",
        "ids": ["Microsoft.VCRedist.2015+.x64","Microsoft.VCRedist.2015+.x86",
                "Microsoft.VCRedist.2012.x64","Microsoft.VCRedist.2012.x86"] }
    },
    {
      "id": "vscode",
      "name": "VS Code",
      "category": "ide",
      "default": true,
      "install": { "method": "winget", "id": "Microsoft.VisualStudioCode", "scope": "user" },
      "config":  { "source": "configs/vscode", "extensions": "configs/vscode/extensions.txt" }
    },
    {
      "id": "lmstudio",
      "name": "LM Studio",
      "category": "ai",
      "default": false,
      "install": { "method": "winget", "id": "ElementLabs.LMStudio" },
      "config":  { "source": "configs/lmstudio", "targets": ["%USERPROFILE%/.lmstudio"],
                   "applyWhen": "ask" }       // always | ifInstalled | ask
    }
  ]
}
```

### 6.1.1 更新检测与升级

已装软件的实际包 ID 经常和清单不一致（`Google.Chrome.EXE`、`OpenJS.NodeJS.24`、应用商店版的 OBS 和微信），所以检测与升级都按**实际安装的包**进行（`WingetPackages`）：

1. 解析一次 `winget upgrade` 的表格（含“需要显式目标”的第二张表）。表头随系统语言变化，因此按行从右向左读取：源、可用版本、当前版本、ID、其余为名称。
2. 按顺序匹配清单条目：ID 完全一致；仅多一个版本号或安装器后缀的变体（`.24`、`.EXE`、`.MSI`，不含 `.LTS`、`.Community` 这类不同产品）；应用商店版按名称匹配。`manual` / `github-release` / `exe` / `local` 条目按名称匹配，也可用 `detect.wingetId` 指明。
3. 升级时使用匹配到的 ID 和源。安装器类型不同导致 winget 无法覆盖时，明确提示改在软件内更新。
4. winget 不认识的 `github-release` 条目：已装版本（注册表 `DisplayVersion`）低于最新发布时标记可更新，点更新打开发布版选择。只查询已安装的条目（GitHub 匿名接口每小时 60 次），且不阻塞安装中心加载。

没有自动更新途径的软件不标“可更新”。

### 6.2 安装方式字段表

| method | 关键字段 | 行为 |
|---|---|---|
| `winget` | `id`, `scope?`, `version?` | `winget install`；`version` 缺省即最新 |
| `winget-bundle` | `ids[]` | 批量 winget（运行库等依赖合集） |
| `portable` | `url`, `sha256`, `extractTo`, `strip?`, `path[]` | 下载→校验→解压→追加 PATH |
| `git` | `repo`, `branch?`, `dest`, `path[]` | 克隆/更新→追加 PATH |
| `conda` | `envFile`, `envName` | `conda env create -f`（仅环境定义） |
| `vscode-ext` | `extensions`(txt) | `code --install-extension` 批量 |
| `exe` | `url`, `sha256?`, `args?` | 下载安装程序，有校验值时先核对，再运行 |
| `local` | 本地安装包路径 | 运行随仓库或本机提供的安装包 |
| `manual` | `url` | 不自动安装，打开下载页 |
| `github-release` | `repo` | 在界面里从发行版选择文件下载安装 |
| `github-setup` | `repo`, `asset`, `sums`, `run`, `detect` … | 下载发行版、核对 SHA-256、运行自带安装命令（§21） |
| `script` | `run`(ps1) | 自定义后置步骤 |

### 6.3 Profile（预设）

```jsonc
// profiles/dev.json
{ "name": "dev", "extends": null,
  "select": ["@category:dev", "@category:system", "@category:ide"],
  "deselect": ["flutter", "android-studio"] }   // 在分类基础上逐项增减
```

### 6.4 路径变量解析

- 变量来源：`catalog.pathVars` 默认值；GUI 在设置页改过的值（保存在数据目录的 `settings.json`）覆盖默认值。
- 默认值：`DevRoot=%USERPROFILE%/dev`、`ToolsDir=%LOCALAPPDATA%/tools`。
- 解析：先展开 `${Var}`，再展开环境变量（`%...%`）。

### 6.5 configs/ 与配置位置映射

```
configs/
├─ vscode/   settings.json · keybindings.json · extensions.txt
├─ git/      .gitconfig
├─ ssh/      config · known_hosts        （私钥不在此，见 §9）
├─ env/      env.json（PATH 条目 + 变量：JAVA_HOME、GOPATH…）
├─ lmstudio/ …（应用偏好，路径待核实）
└─ <app>/    …（可扩展）
```

| 配置 | 目标路径（示例） | apply 策略 |
|---|---|---|
| VS Code 设置/键位 | `%APPDATA%/Code/User/` | always（先备份） |
| VS Code 扩展 | `code --install-extension`（约 80 个） | ifInstalled |
| Git 全局 | `%USERPROFILE%/.gitconfig` | always |
| SSH host/known_hosts | `%USERPROFILE%/.ssh/` | always（不含私钥） |
| 环境变量 & PATH | 用户/系统环境 | always（去重） |
| LM Studio 等应用偏好 | 各自配置目录 | ask / ifInstalled |

---

## 7. 安装引擎设计（OwOWinDeployer.Core）

### 7.1 执行流程

```
load(catalog) → resolve(selection: profile + GUI 勾选)
  → topo-sort(depends) → 逐项:
        detect()  ── 已装? ──► skip（记录）
            │未装
        install(method)  →  setEnv/PATH  →  applyConfig
            │
        record(status: ok/skip/fail)
  → 广播 WM_SETTINGCHANGE（PATH 生效）
  → 汇总报告（ok/skip/fail 计数 + 失败明细 + 日志路径）
```

### 7.2 关键点

- **幂等检测**：`winget list --id` / 命令在 PATH / 目标目录存在且版本匹配 / conda env 存在。
- **提权**：启动时判断是否需要管理员（机器级 winget、系统 PATH、装杀软）；需要则一次性 `runas` 自提权重启，避免逐项弹 UAC。
- **PATH/环境变量**：通过注册表（`HKCU/HKLM Environment`）写入，去重，结束广播 `WM_SETTINGCHANGE`；区分用户级 / 机器级。读写都走 `EnvStore`：保留原始写法和类型（`REG_EXPAND_SZ`），只写改过的那几个；写之前核对现值，别的程序刚改过时一个都不写。页面保存前由 `EnvUndo` 存下原值（最近 10 次，用 DPAPI 加密），可以撤销。
- **卸载只删自己的**（`OwnFolder`）：
  - 配置只删清单 `config.files` 列出的文件；没有列的不提供“删除配置”，因为以软件命名的目录里也可能有聊天记录、模型和凭据（LM Studio）。配置目录是公共目录又没写 `files` 时，`CatalogValidator` 报错。
  - 用户目录、AppData 各层、盘符根、Windows、Program Files、工具根目录和它们的上级一律拒绝（`PathGuard.IsShared`）。
  - 便携包安装时用 `InstallRecord` 记下放进去的文件和新建的文件夹；装进已有内容的文件夹时，卸载、取消和回滚都只动记录里的。没有记录、名字又对不上的，拒绝并说明。
  - 自动识别到的位置只用于启动。删除用 `Trash.Send`，进回收站；残留由用户逐项勾选。
- **失败处理**：continue-on-fail，单项失败不阻断其余，最后统一列出。
- **dry-run**：只检测与打印计划，不执行。
- **数据文件**（`DataFile`，App 里所有 JSON 存档共用）：坏一个值只丢这个值，在列表里就丢那一条；原文件另存为 `<文件名>.broken-<时间>`，不互相覆盖。文件被占用时先重试，仍读不到就不写，免得盖掉好的。例外是批量部署的信任名单：有一处坏就整份不用。
- **日志**：控制台友好输出；GUI 的审计日志写入数据目录的 `logs/app.log`，CLI 用 `--log <文件>` 落盘。数据目录是程序旁的 `data/`，只读时改用 `%LOCALAPPDATA%/OwOWinDeployer`。

---

## 8. 配置备份与恢复（"环境复刻器"核心，FR-28）

界面上只有一个“备份与恢复”页：备份（选内容 → 选位置 → 备份）和恢复（选备份包 → 预览 → 恢复），各三步。代码在 `OwOWinDeployer.Core/Backup`。

### 8.1 配置定义

`catalog/backup.json`：每个软件一条，写明文件模式、敏感文件、排除项、只取部分键的 JSON 文件（如 `.claude.json` 的 `mcpServers`）和编辑器扩展命令。只列出本机找到文件的项。用户另可添加任意文件或文件夹。

### 8.2 备份包

一个 zip：`manifest.json` + `files/`。路径写成 `%USERPROFILE%`、`%APPDATA%`、`%DOCUMENTS%`、`${DevRoot}` 等位置加相对部分。目录联接和链接只记录指向，不复制内容。自定义清单、扩展清单、已装软件清单都在 manifest 里。

### 8.3 密钥与凭据

- 默认：定义内文件里的密钥和密码打码，敏感文件不带。勾选“包含密钥和密码”后原样带上；备份包不加密，界面上说明。
- 用户自己添加的文件原样备份，添加时发现疑似密钥会询问。
- **AI Agent 的登录凭据任何情况下都不备份**（NFR-12），恢复时也不写。
- 恢复打码文件时，按键名用目标电脑原有的值填回；没有原值的列出来让用户补填。

### 8.4 恢复

备份包按不可信输入处理：定义内的项只能写到本机定义匹配的位置，`..`、相对路径、未知位置一律拦截；开机启动目录里的文件默认不选。写入前把将被覆盖的文件存到 `data/restore-undo/`（保留 5 份），可撤销。

命令行的 `export` / `apply-config`（`configs/<app>/` 与 `applyWhen`）保持原样。

### 8.5 应用自己的数据

备份页最上面的“OwO! Win Deployer”分三组，可以分别选：设置、宠物（含日记和自己做的宠物）、连接。

- **只带列出来的文件**（`AppData`）：日志、报告、缓存、剪贴板历史、批量部署的身份、自动证书和已信任的指纹都不带。以后新增的文件默认不带，要先决定它属于哪一组。
- **密钥**（`AppDataSecrets`）：默认从包里去掉，不是打码。既看值（DPAPI、令牌、地址里的密码），也看字段名，所以新字段也会被拦下。勾选“包含密钥和密码”后解密放进包里，恢复时用新电脑重新加密。FTP 服务端用户的密码哈希也算密钥。
- **重启后才生效**（`PendingRestore`）：应用在内存里保留这些数据，运行中写文件会被盖掉。先放进 `restore-pending/`，下次启动在读取设置之前套用；中途退出会重做，写不进去就全部改回，连续 3 次失败搁置到 `restore-failed/`，不影响启动。套用前的原文件进 `restore-undo/`。
- **换电脑**时不套用组件位置、安装路径和工具目录。
- **已有宠物存档**时先问用哪一份，默认保留本机的，不合并。

### 8.6 有意不做的

浏览器和聊天软件的数据（大，且与本机加密绑定）；不同 agent 的设置和 MCP 格式互转；Skills 的管理和分发（交给独立项目，这里只备份和还原）；会话记录解析。

### 8.7 SSH（每台新生成）

1. 检测 `~/.ssh/id_ed25519`，无则 `ssh-keygen -t ed25519`（每台独立私钥）。
2. 用已装 `gh` 执行 `gh ssh-key add ~/.ssh/id_ed25519.pub` 登记到 GitHub。
3. 套用 `configs/ssh/config`、`known_hosts`（主机别名等非敏感信息）。
4. 对其它服务器：导出公钥 + 生成「待登记清单」提示你手动 `ssh-copy-id`。

> 仓库只存 `config` + `known_hosts` + 公钥，**私钥永不入库**。

---

## 9. 界面设计（软件安装中心）

WPF 主界面采用「左侧导航 + 顶栏 + 内容区」布局（类 WinUI NavigationView），核心是一个图标化、卡片式的「软件安装中心」。

### 9.1 导航与页面

侧栏按组排列；实际显示哪些页面由使用场景决定（§19）。

| 组 | 页面 |
|---|---|
| 部署 | **软件安装中心**（首页，FR-1）· 备份与恢复（§8）· 运行进度（§9.3） |
| 系统 | 系统概览 · 能效管理 · 系统维护 · 磁盘清理（§20）· 进程管理 · 启动项 · 环境变量 |
| 开发 | 终端 · 远程桌面 · 服务配置 · FTP 传输 · 剪贴板同步 · Cloudflare DDNS · WSL · 系统调优 · Hosts 映射 · 高级工具 |
| 工具箱 | 宠物小窝 · 打字测速 · AI 额度 · SSH 与远程部署 · 网络工具 · 字符串工具 |
| 其他 | 快速启动 · 日志 · 关于 · 设置 |

安装中心顶部是一行工具栏：搜索、“快速勾选”菜单（全选、反选、恢复默认、预设方案 dev / full / ai-station）、“筛选”（安装状态与分组）、“更新”菜单、平铺与列表切换、刷新；标题旁显示已选计数和“开始安装”。

### 9.2 软件安装中心（首页）

按分类分区，每区一组**软件卡片**网格，每张卡片包含：

- **图标**：软件品牌图标（§9.4）。
- **标题**：软件名。
- **简述**：一句话说明（catalog 新增 `summary` 字段）。
- **标签**：安装方式（winget / 便携包 …）+ 状态徽标（已装 ✓ / 未装 / 可更新）。
- **选择**：右上勾选框，选中即纳入本次安装；默认预选来自 `default` 字段（强制层预选、可选层留空）。

→ 完全可见、可逐项开关，满足 FR-1 与「安装中心导航页」诉求。

首页有“平铺”和“列表”两种显示方式，选择保存在设置里（`InstallListView`）。分类标题和软件行放进同一个虚拟化 `ListBox`（平铺时每行若干卡片，列数随宽度变化），只生成屏幕上的行：356 项整页生成时每次进入约 1.2 秒，现在首帧不到 0.1 秒。行附加到列表之前页面盖一层加载提示，避免点到半成品。

### 9.3 运行进度

- **总览**：总进度条 + 总体预计剩余时间 + 计数（成功 / 进行中 / 排队 / 失败）。
- **当前任务详情**：正在安装的软件、当前步骤（下载 → 校验 → 解压 → 配置 → 设置 PATH）、单项进度条、已下载 / 总大小、下载速度、单项预计时间。
- **任务列表**：每项状态徽标，失败可重试。
- **实时日志**：可展开滚动日志；结束给汇总。

> 预计时间为估算：便携包按「剩余字节 ÷ 实时速度」算单项 ETA；winget 项无确定大小时显示「进行中」。

### 9.4 图标方案（实现要点）

winget 等来源无统一图标 API，方案：

- **应用图标**：源文件是 `assets/branding/app-icon.svg`（32 像素及以上）和 `app-icon-small.svg`（更小的尺寸，眼睛更大、没有细节）。修改后运行 `scripts/build-icon.ps1` 生成 `app.ico` 和 512 像素的 PNG，并把 `AppUserModel.IconRevision` 加 1，否则同版本的通知仍显示旧图标。更新后的介绍（`LogoChangeView`）放在欢迎窗口里，不另开窗口；它用同样的路径画出各个部件，测试会检查与 SVG 一致。`AppSettings.LogoChangeSeen` 保证只对老用户显示一次。
- 仓库内置 `assets/icons/<id>.(png|svg)`，随 catalog 维护——离线可用、风格可控。
- catalog 新增字段：`summary`（卡片简述）、`icon`（图标路径/URL）、`homepage?`（详情链接）。
- 回退：分类色块 + 首字母；「已装」项可用 `ExtractAssociatedIcon` 从本机 exe 提取图标。

### 9.5 设计语言

浅 / 深双主题；扁平、卡片化、留白充分，无多余阴影渐变。图标用品牌色，主操作用强调色，状态用语义色（成功 / 警告 / 失败）。以上是默认的“经典”风格；另一套“清透”风格见 §22。

---

## 10. 安全考量

- **SSH 私钥**：每台新生成、永不入库（已定）。
- **公开仓库**：`Tommy131/OwO-WinDeployer` 是公开仓库。私钥、令牌、git 身份和编辑器设置所在的 `configs/` 子目录由 `.gitignore` 排除。
- **配置内敏感信息**：应用配置（如 LM Studio、Git credential、各类 token/API key）导出时按「脱敏/排除清单」过滤，默认**不入库**；确需同步的密钥走独立安全通道（Bitwarden/U 盘）。**（开放问题 §14）**
- **便携包完整性**：`sha256` 校验，防下载污染。
- **提权范围**：仅在确需时提权，操作集中可审计。

---

## 11. 引导与分发

### 11.1 bootstrap.ps1（`irm｜iex` 一行上机）

```
irm https://raw.githubusercontent.com/Tommy131/OwO-WinDeployer/main/bootstrap/bootstrap.ps1 | iex
```

流程：检查 winget(App Installer) → 缺 git 时 `winget install Git.Git` → 把仓库克隆到 `%USERPROFILE%\.owo-win-deployer`（已有则 `git pull`）→ 从 GitHub Release 下载 `OwOWinDeployer.exe` 放进该目录并启动；下载失败且装了 .NET SDK 时改为从源码运行。

### 11.2 分发方式

- **在线**：上面的引导脚本。
- **离线**：发行页的三个 ZIP，解压即用，清单与资源都在包内。
- 便携包类软件按清单内的官方地址联网下载；离线场景用 CLI `download-only` 预下载。

---

## 12. 仓库结构

```
OwO-WinDeployer/
├─ src/            Core · App · Cli · Core.Tests · App.Tests（见 §5.1）
├─ catalog/        catalog.json · i18n/ · profiles/ · hosts.example.json
├─ configs/        配置仓库（个人目录默认不入库）
├─ assets/         图标 · 截图
├─ pets/           大家投稿的桌宠（index.json）
├─ tools/          随附的 smartctl
├─ bootstrap/      bootstrap.ps1
├─ scripts/        build.ps1 · check-i18n.ps1 · check-version-sync.ps1 · preview.ps1
├─ docs/           DESIGN.md（本文档）· CHANGELOG.md · TODO.md · wiki/
├─ .github/        release.yml · release-body.md
└─ OwOWinDeployer.sln
```

---

## 13. 开发路线图（建议分阶段）

| 里程碑 | 内容 | 价值 |
|---|---|---|
| **M1 引擎打通（CLI）** | 数据模型 + catalog 种子 + bootstrap + Core 引擎跑通 `winget/winget-bundle/portable/vscode-ext/env` | 不投 GUI 即可验证核心可行性 |
| **M2 配置同步 + 导出** | configs 结构、apply/export、SSH 每台新生成、路径变量向导 | 「环境复刻器」成形 |
| **M3 WPF GUI** | 安装中心（图标卡片）/ Profile / 配置面板 / 运行进度（ETA）/ 导出 / 设置 | 交付主交互（见 §9） |
| **M4 多机同步 + 发布** | profiles 完善、sync 闭环、CI 出单文件 exe + Release | 可日常多机使用 |
| **M5 系统管理与专业工具** | 系统概览 / 维护、WSL、系统调优、高级工具、服务 / FTP / Cloudflare DDNS（按使用场景显示，§19） | 专业运维能力 |
| **M6 局域网剪贴板同步** | UDP 发现 + PIN 配对（J-PAKE）+ AES-GCM 加密链路 + 文本/图片共享板（见 §15） | 多设备即时共享剪贴板 |

---

## 14. 早期开放问题的结论

| 问题 | 结论 |
|---|---|
| 默认根目录 | `DevRoot=%USERPROFILE%/dev`、`ToolsDir=%LOCALAPPDATA%/tools`，设置页可改 |
| 配置内的敏感信息 | 导出时按关键词脱敏（可自定义），个人目录默认不入库 |
| 是否需要 CLI | 需要，已提供（`owowindeployer` / `owodeploy`） |
| 预设集合 | `dev` / `full` / `ai-station`，安装中心可把当前勾选另存为方案 |
| 与本机的差异对比 | 已提供：恢复环境配置前列出新增和覆盖的文件 |

---

## 15. 局域网剪贴板同步（FR-11 · M6）

发现局域网内**同样运行本应用**的设备，经 PIN 配对后端到端加密共享剪贴板（文本 + 图片）：双向同步、预览、集中管理。引擎全部在 App 层（`Services/Clip`，与 FTP 服务端同构——网络型功能内聚于 App，不污染 Core），协议 / 加密类保持 UI 无关以便单测与未来下沉。入口在「开发工具」组、**「开发与运维」场景显示**（与 FTP / Cloudflare 一致，因其监听端口）。

### 15.1 模块与依赖

| 组件 | 文件 | 职责 |
|---|---|---|
| 发现 | `PeerDiscovery` | UDP 多播（`239.255.71.84`，TTL 1）周期信标：广播 `id/设备名/TCP端口/版本`，监听并维护在线 peer 列表（仅暴露在线状态，**不经此通道传任何剪贴板数据**）。 |
| 配对 | `ClipLink`（握手部分）+ `ClipPinDialog` | 发起方拨号、加入方应答；`ClipPake` 执行 J-PAKE 并做双向密钥确认。 |
| 加密 | `ClipCrypto` | PIN 生成；HKDF 从 PAKE 共享秘密派生会话密钥；AES-256-GCM 封包。 |
| 传输 | `ClipProtocol` + `ClipLink` | 4 字节大端长度前缀分帧；握手为明文 JSON 帧，配对后为 AES-GCM 密文帧。 |
| 监听 | `ClipboardMonitor` | Win32 `AddClipboardFormatListener`（消息专用窗口，事件驱动非轮询）捕获本机文本 / 图片；带回声抑制。 |
| 编排 | `ClipSyncManager` | 拥有发现 / 监听器 / TcpListener / 链路集 / 共享板；强制设备上限；应用「自动镜像」「落盘」开关；按 id 去重的 mesh 转发，使 3+ 设备一致。 |
| 持久化 | `ClipConfigStore` | 设置 → `clipsync.json`；**仅在用户开启时**历史 → `clipsync-history.json`（设置永不含剪贴板内容）。 |
| UI | `ViewModels/Clip` · `Views/Clip` | 三 Tab：设备与配对（发现 / 邀请 / 启停 / 日志）、共享剪贴板（板 + 预览 + 集中管理）、设置。 |

### 15.2 PIN 配对握手（J-PAKE）

> 发起方 A 生成并**屏幕显示** 6 位 PIN（口头告知 B），A 拨号连接 B；B 收到入站连接后被提示输入 PIN（同一连接最多重试 5 次）。

6 位 PIN 只有 10^6 种，因此线路上不能出现任何可以离线验证猜测的数据。握手采用 PAKE：**J-PAKE**（RFC 8236，3072 位群），使用 BouncyCastle 的实现，群运算与零知识证明不自行编写。`ClipPake` 只负责把数值搬上线路。

1. **A→B** `Hello{ magic, proto, id_A, 设备名 }`。
2. 每次尝试是一轮全新的 J-PAKE（新的临时密钥），参与者标识为 `initiator:id_A` / `joiner:id_B`：
   1. **A→B** `Round1`（两个临时公钥及其零知识证明）。
   2. **B**（用户输入 PIN）**→A** `ReplyB{ id_B, 设备名, Round1, Round2 }`。
   3. **A→B** `Round2`。
   4. **B→A** `ConfirmB{ tag_B }`（密钥确认）。
   5. **A** 校验 `tag_B`：失败回 `AuthA{Ok=false}`（B 重试）；成功回 `AuthA{Ok=true, tag_A}`。
3. **B** 校验 `tag_A`；双方 `SK = HKDF(K, "owo-clip-session-v2")`，`K` 为 J-PAKE 的共享秘密，此后全程 AES-256-GCM。

**威胁模型**：LAN 含被动嗅探与主动攻击。

- 嗅探者拿到完整握手，也无法离线验证 PIN 猜测；即使事后得知 PIN，也推不出会话密钥。
- 主动攻击者（冒充任一方或居中）每轮只能在线验证一个猜测。发起方每次邀请最多接受 5 轮，每次邀请换新 PIN；加入方每一轮都需要用户亲自输入。
- 由 A 最后出示密钥确认，对方未先证明知道 PIN 时拿不到可验证的数据。
- **邀请时限**：发起方 3 分钟（`ClipPeersViewModel` 的取消令牌覆盖整个握手，含等待对方输入），超时即断开。加入方自身不设时限，对话框会留着，但此时输入的 PIN 已经无效。
- 握手帧上限 16 KB，超长数值在运算前拒绝。

**协议版本**：`ClipEdition.Proto = 2`。v1（PBKDF2 + HMAC）的握手可被嗅探者离线穷举出 PIN 与会话密钥，已移除且不兼容，两台设备都需升级。新版加入方收到 v1 邀请时提示协议版本不兼容；发起方根据发现信标中的版本号在拨号前给出同样提示。手动按 IP 连接旧版（此时不知道对方版本）或旧版邀请新版时，发起方只看到连接被关闭，版本不兼容的提示记在加入方的日志里。

### 15.3 数据流与一致性

- **本机复制** → `ClipboardMonitor` 捕获 → 标记来源 → 入板 → 广播 `Entry` 给所有链路。
- **收到 `Entry`** → 按 `Id` 去重（`_seenIds`）→ 入板 →（可选）镜像到本机剪贴板（抑制回声）→ 转发给其它链路（mesh）。
- **删除** → 本地移除 + 广播 `Delete`；新链路建立时互发 `Board` 全量做合并。
- **回声抑制**：镜像到本机前 `Suppress(contentHash)`，避免「写本机 → 触发监听 → 再广播」的环。

### 15.4 安全与边界

- 凭据/会话密钥**永不入库**；PIN 仅驻留内存且短时有效。
- 剪贴板内容**默认仅存内存**，退出即清；落盘为显式开关（写数据目录，可一键清空）。
- 默认**不自动写入本机剪贴板**（避免覆盖当前内容），由「自动镜像」开关开启。
- 仅监听 LAN；图片设大小上限，超限丢弃；坏帧 / 认证失败静默丢弃，后台线程不崩。

### 15.5 设备上限与扩展预留

社区版 `ClipEdition.MaxPeers = 2`（即 1 条远程链路），配对时强制。传输抽象使未来 `RelayTransport`（经服务器中转）可替换 LAN 直连，从而解除上限并支持跨局域网/跨网段——板与 UI 逻辑无需改动。

### 15.6 开放问题

1. **配对记忆**：是否在首次 PIN 配对后保存长期信任（派生长期密钥），免去每次重新输 PIN？（当前为每会话配对，更安全。）
2. **文件类型**：v1 支持文本 + 图片；是否扩展到文件 / 文件列表（接近 FTP 传输工作量）。

---

## 16. FTP 后台并行传输（FR-12 · M5）

FTP 客户端将目录浏览与文件传输视为两类独立通道。页面持有的控制连接仅用于列目录、切换目录和文件管理；每个物理传输任务通过 `FtpTransferSessionFactory` 建立独立认证会话，由 `FtpTransferCoordinator` 调度。服务层不依赖 WPF，状态通过线程安全模型暴露给 ViewModel。

### 16.1 调度与连接预算

- 默认同时传输 4 个文件，用户可在队列头部动态调整为 1–8；固定工作线程按当前上限启停，不重建队列。
- 全局传输连接预算为 8。一个普通上传/下载占 1 条连接；分段下载的各段共享同一预算，避免文件并行与分段并行相乘后压垮客户端或服务端。
- 目录展开为逐个文件的独立任务，先规划完再入队（见 §16.6）；空目录作为显式目录任务保留。
- 单任务失败不停止其它任务，失败行保留错误信息；已完成和已取消项可批量清除。

### 16.2 大文件下载与落盘

- 小于 64 MiB 的文件使用单通道；达到阈值后按大小切为 2–4 段，各段使用独立 FTP 会话和 `REST` 偏移并发读取。
- 服务器拒绝范围读取时，仅回退一次到普通单通道下载。
- 下载先写入同目录的 `.owo-part-*` 临时文件，校验最终长度后原子替换目标文件；不破坏原有目标。
- 上传按文件并行，不做分段；先上传到同目录临时名，核对字节数后经 `RNFR/RNTO` 发布到目标名，因此取消不会删除原有目标。
- **续传**（1 MB 起，FTP 和 SFTP）：半成品的名字由来源和它的大小、修改时间算出（下载 `<名字>.owo-part-…`，上传 `.<名字>.owo-upload-…`），取消或断开后保留，再传同一个文件时接着传；来源变了就删掉旧的重来。服务器不支持时从头传。更小的文件和服务器互传不续传，取消后用新会话删除临时文件，清理失败要显示残留路径。
- 传输保留修改时间：上传后用 `MFMT`，下载后用 `MDTM`。

### 16.3 取消与生命周期

任务状态依次为 `Queued → Connecting → Transferring → Completing → Completed`；取消可从未终止状态进入 `Canceling → Canceled`，进入取消态后不得因完成竞争回到成功态。单项取消只影响对应文件；“全部取消”和带活动任务的断开连接同时取消目录规划与队列任务，并等待调度器释放会话。应用关闭时按相同顺序停止 UI 定时器、取消任务、释放客户端连接，再停止 FTP 服务端。

### 16.4 页面与高频刷新

- 未连接的一侧显示已保存站点和“新建连接”；连接的打开、新建、保存、删除都在弹窗 `FtpConnectDialog` 中进行，不占用文件列表的高度。已连接的服务器显示为标签，悬停查看账号、地址与 TLS 模式。
- 双栏文件浏览占据主要高度。底部传输队列默认展开，可折叠，展示方向、文件、目标、大小、进度、速度、剩余时间、状态和单项取消。
- 客户端协议日志先写入并发队列，每 250 ms 合并更新 UI；服务端协议日志最多保留 500 行，每 1 秒生成一次快照。连接变化只标记脏状态，在同一定时器内重建列表，禁止每条 FTP 命令向 Dispatcher 投递 UI 工作。

### 16.5 服务器互传

`FtpRelayExecutor` 把文件从一台 FTP 服务器经内存中的有界管道（1 MiB）直接写到另一台，不落本地磁盘，两侧可以分别使用明文或 FTPS。不使用 FXP，因为它依赖指向第三方地址的 PORT 命令，服务器常为防反弹攻击而拒绝。

- 复用 `FtpTransferCoordinator` 排队；`PlanRelayAsync` 先列完目录树再入队，避免把文件夹复制进自身时无限展开。
- 先写同目录临时名，核对字节数后改名发布；失败或取消时用新连接清理，清理失败则报告残留路径。
- 目标已存在时默认拒绝；选择覆盖且服务器不允许改名覆盖时，先备份旧文件，发布失败则还原。
- 来自源服务器的路径含 `..`、反斜杠或控制字符时，拒绝该任务。

### 16.6 多会话工作区

- 客户端左右两侧各显示一个端点：本机或任意已连接的服务器。上传、下载、互传由两侧的端点类型决定，共用一套拖放规则和一个队列。
- 入队前先完整规划并检查目标是否有同名文件，默认不覆盖。因此目录规划不再边扫描边入队。
- 同名文件逐个选择：覆盖、跳过、两份都留，或只覆盖较旧的（`FtpConflictDialog`，显示两边的大小和时间）。每行默认“两份都留”；读不到时间的不当作较旧。
- 浏览用的控制连接被服务器闲置断开时，下一次操作自动重连并回到原目录。
- FTPS 数据通道必须出示与控制通道相同的证书；服务端的 PORT/EPRT 只允许连回客户端自身地址。

设计与取舍见 `docs/superpowers/specs/2026-12-22-ftp-workspace-and-shell-design.md`。

### 16.7 SFTP 客户端

客户端按 `FtpModes`（`sftp` / `explicit` / `implicit` / `none`）选择协议，值沿用已保存连接里的 `TlsMode` 字段，旧数据无需迁移。`IFtpRemoteClient` 统一浏览、改动和传输，`FtpClient` 与 `SftpRemoteClient` 各实现一份；规划、队列、互传和同名处理不区分协议，SFTP 与 FTP 可以互传。自带服务端仍只有 FTP/FTPS。

- SSH 协议使用 SSH.NET，不自行实现加密。库和服务器的错误统一转成 `IOException`，因为发布与清理逻辑依赖它。
- **主机密钥**：SSH 没有证书机构，因此首次连接和每次变更都要用户确认指纹，存入 `ftp_trust.json`（键为 `sftp://host:port`）。确认之前不发送登录信息。
- **私钥登录**：只用私钥，密码框此时是私钥口令，不会发给服务器。RSA 私钥先用 SHA-2 签名，`ssh-rsa` 留给旧服务器。
- **符号链接**：SSH.NET 按路径删除或改名时会先解析链接，会误动目标文件，所以先从目录列表取得条目本身再操作。递归删除只删链接；传输文件夹时跳过链接文件夹（可能成环）和管道、设备等特殊文件，并写入协议日志。
- 每个传输任务单独建立 SSH 连接，与 FTP 相同；大量小文件时握手开销明显，后续可考虑复用连接。
- **分组与克隆**：`FtpSitesViewModel` 管理顺序、分组和克隆，控件 `FtpSiteList` 供弹窗和未连接的面板共用。连接只多存一个分组名，仍在 `ftp-clients.json`，旧版本可继续读取；分组的顺序、空分组和折叠状态存在 `ftp-client-groups.json`，丢失时按连接里的分组名重建。
- 集成测试 `SftpIntegrationTests` 使用 paramiko 实现的真实 SSH 服务器，未安装 Python 与 paramiko 时标记为跳过。

### 16.8 服务端的目录与安全

- **挂载**（`FtpMount`：别名、文件夹、只读）：用户、用户组和匿名各自配置，用户没有时用组的。`FtpVirtualFs.Resolve` 先按别名找到根，再检查越界，`..` 和目录联接都出不去。别名与主目录里的同名文件夹冲突时以别名为准，只列一次。
- **受保护的位置**：主目录、挂载目录和包含它们的上级，不能删除、改名或覆盖。按真实路径判断，因为 Windows 会忽略名字结尾的点和空格；这类名字、设备名和数据流一律拒绝。
- **登录失败**：同一来源连错几次后延迟并暂时拒绝；10 分钟后过期，登录成功后清零，最多记 4096 个来源。
- **配置错误不悄悄改正**：端口、证书、匿名目录填错时提示并拒绝保存或启动。协议回复统一用英文，不含本机真实路径。
- `REST` 只对紧接着的传输有效，中间只允许 `PASV`、`EPSV`、`PORT`、`EPRT`；续传上传需要“追加”权限。
- FTPS 数据写完先发 `close_notify` 再回 226，由严格客户端测试守着（`FtpStrictTlsTests`）。

---

## 17. 远程桌面（FR-14 · M5）

每个连接有一种类型（`GnomeRemoteProfile.Type`，字符串）：

| 类型 | 对象 | 客户端 | 和 GNOME 的区别 |
|---|---|---|---|
| `gnome` | Ubuntu GNOME | mstsc，回退 FreeRDP | — |
| `windows` | Windows | 同上 | 不写 `use redirection server name` |
| `linux` | xrdp、KDE（KRdp） | 同上 | 同 `windows`；也不发送 USB 重定向。只提供 TLS 的服务端由协商回退处理 |
| `vnc` | macOS、只有 VNC 的 Linux | TigerVNC → TightVNC → `PATH` 里的 `vncviewer.exe`（不含 RealVNC） | 见下 |

- **旧数据**：没有类型的连接是 `gnome`，生成的 `.rdp` 与只支持 GNOME 时逐字节相同（有测试）。导航键 `nav.gnomeRemoteDesktop`、文件名 `gnome-remote-desktop.json` 和凭据名称不改，它们存在用户的快捷方式、备份和 Windows 里。不认识的类型和字段原样保留；v1.10.0 及更早的版本会把新类型当成 GNOME，保存后丢掉类型。
- **VNC**（`VncClient`）：不自己写协议。命令行只有 `主机::端口`（默认 5900），密码由查看器询问，应用不保存。主机名只允许固定的字符、不能以 `-` 开头，防止被当成选项。VNC 不加密，页面说明只在可信网络或隧道里使用。
- **页面**：“保存”和“打开桌面”固定在底部；错误标在对应的输入框旁；有修改时，切换或新建前问保存、放弃还是取消（离开页面时不问）。端口没改过时跟着类型变。USB/IP 只对 `gnome` 和 `linux` 显示。
- **限制**：四种类型都没有连过真机，只测过生成的文件和参数。

以下几节说明 RDP，尤其是 GNOME。

Windows 自带 `mstsc.exe` 能够连接 Ubuntu GNOME Remote Desktop，但其站点信息和凭据保存行为容易受到 RDP 协商模式影响。本应用提供一个站点管理页：保存非敏感连接元数据，按站点生成 `.rdp` 文件，并在连接前将密码写入当前 Windows 用户的 Credential Manager。GNOME system remote-login 需要客户端完成一次 RDP server-redirection handover 才能进入 GDM 多用户登录界面，因此优先由 `mstsc.exe` 打开生成的 `.rdp` 文件；只有系统客户端不可用或无法启动时，才回退到应用目录、FreeRDP 安装目录或 `PATH` 中的 `wfreerdp.exe` / `wlfreerdp.exe`。

### 17.1 连接与兼容性

- 默认端口为 `3389`，连接前可以执行 TCP 端口探测；探测只验证网络可达性，不伪装成完整身份验证。
- 生成的 RDP 文件启用 `enablecredsspsupport:i:1`、`negotiate security layer:i:1` 和 `authentication level:i:2`，让 `mstsc.exe` 使用 GNOME Remote Desktop 当前常见的 CredSSP / NLA 路径。
- 生成的 RDP 文件固定包含 `use redirection server name:i:1`。这是 GNOME Remote Desktop 官方 system remote-login handover 所要求的配置：服务端发送 Server Redirection 后，`mstsc.exe` 才会重新连接到 GDM 的远程显示并呈现多用户登录界面。
- FreeRDP 启动时不强制指定单一安全层，交给其协议协商覆盖 GNOME 的 NLA/CredSSP 与 TLS/RDSTLS 变体；密码通过标准输入传递，不出现在命令行参数中。由于当前 FreeRDP 命令行客户端不会把 `use redirection server name:i:1` 映射为对应的 RDSTLS handover 行为，它仅作为无 `mstsc.exe` 环境的兼容回退。RDP 文件只保存主机、端口、用户名、分辨率和兼容参数，不包含密码。
- 站点可以启动全屏或固定分辨率，支持 IPv4、DNS 主机名和 IPv6（生成 `full address` 时自动保留方括号）。
- 连接页在打开桌面前列出当前已就绪的本地硬盘（含 USB 存储卷）和已连接的 USB 设备，由用户勾选。未勾选时不重定向。硬盘写入 `drivestoredirect`（盘符，可选 `DynamicDrives`）；USB 设备写入 `usbdevicestoredirect` 的实例路径。键鼠不列入清单，避免把本机输入设备交出去。
- `mstsc` 只有在本机策略 `fUsbRedirectionEnableMode` 允许时才执行 USB 重定向。页面在策略关闭时说明这一点，并可由用户确认后为所有用户写入该策略（需要管理员）。硬盘共享不依赖该策略。
- FreeRDP 回退把已选盘符映射为 `/drive:`，把已选 USB 的 VID/PID 映射为 `/usb:id:`。`DynamicDrives` 仅对 `mstsc` 生效。
- 截至 GNOME Remote Desktop 49，服务端实现了剪贴板、音频和显示通道，没有 RDP 驱动器重定向（RDPDR）和原始 USB 通道（URBDRC）。因此勾选的硬盘和 USB 设备会被 Windows 客户端发起重定向，但当前 Ubuntu GNOME 远程桌面不会把它们挂进会话；存储设备仍按盘符写入配置，以便服务端日后支持或连接其它接受这些通道的 RDP 服务。

### 17.2 存储与生命周期

- 站点元数据存放在运行时数据目录的 `gnome-remote-desktop.json`，密码不进入 JSON、RDP 文件、日志或审计正文。
- `.rdp` 文件写入运行时数据目录的 `gnome-rdp/`，每个站点使用稳定 ID 命名，便于诊断和重新打开。
- 勾选保存密码时按 `mstsc`/`cmdkey` 规则写入 `CRED_TYPE_GENERIC` 的 `TERMSRV/<host>`（默认 3389）或 `TERMSRV/<host>:<port>` 凭据；应用会兼容旧版本写入的带端口 Generic 凭据和 Domain 凭据。取消勾选或删除站点时删除对应凭据。未保存密码的连接由客户端在启动时询问。
- 服务层只负责生成配置、凭据和启动 FreeRDP/mstsc 进程；桌面会话生命周期由远程桌面客户端管理，应用退出不强制终止已打开的远程桌面。

### 17.3 把 USB 设备交给远程 Linux（USB/IP）

GNOME Remote Desktop 没有原始 USB 通道，连接页的勾选不能让远程 Ubuntu 出现 `/dev/ttyUSB0` 这类设备节点。需要把插在 Windows 上的 USB 设备交给远程 Linux 时，使用 usbipd-win。

- 软件清单增加可选条目 `usbipd`（winget `dorssel.usbipd-win`，不预选）。同一页面也可以直接安装。安装程序为本机局域网放行 TCP `3240`。
- 页面执行 `usbipd list` 并列出已连接设备。共享执行 `usbipd bind --busid=`，停止共享执行 `usbipd unbind --busid=`。两者需要管理员。`bind` 会把设备从 Windows 卸下，并在重启后仍然保持可被接入。
- 页面按所选本机 IPv4 和 BUSID 生成 Debian/Ubuntu 命令：安装 `linux-tools-generic` 与当前内核的 `linux-tools`，加载 `usbip-core` 和 `vhci-hcd`，然后 `usbip list` / `usbip attach`。用完后的 `usbip detach` 写在命令末尾的注释里。Fedora 只更换安装包名。
- 远程 Linux 必须能访问所选 Windows 地址的 TCP `3240`。该端口只应留在可信局域网或 VPN 内。
- 批量传输设备（串口、开发板、加密狗）适合这条路径。等时设备（摄像头、麦克风）不保证可用。

---

## 18. 应用框架、网络工具与桌宠（FR-15 ~ FR-20、FR-24 ~ FR-26）

### 18.1 应用框架

- **侧栏**（`NavRail`）：200 / 60 像素两档；收起后按钮、图标和分隔线在同一列居中。窗口宽度小于 920 时自动收起；只有在宽窗口中的选择会被记住。收起后显示全部分组的图标，因为此时没有分组标题可以展开。
- **状态栏**（`StatusBarViewModel`）：只汇总各页面已有的状态，不保存自己的数据。显示安装任务、FTP 传输、已连接的 FTP 服务器（悬停看详情，断开时警告）、FTP 服务端、DDNS 监听、硬件过热和当前权限，点击进入对应页面。
- **全局搜索**（`GlobalSearchViewModel`）：每次打开时收集条目，使用场景之外的页面只在输入关键字时列出，打开前先说明（§19）；系统版本过低的页面不出现。终端页不响应 `Ctrl+K`，因为 Shell 自己使用该组合键，此时可用侧栏的搜索按钮。
- **设置**（`SettingsStore`）：全进程共享一个 `AppSettings` 实例。此前设置页持有自己的副本，保存时会用旧值覆盖别处的修改。

**设置页**（`SettingsViewModel.Section`）：总览列出分类，点开后只显示这一类，返回键和 `Alt+←` 回到总览。每张卡片登记在 `SettingsViewModel.Cards`，全局搜索据此直达；测试会检查登记与界面一致。桌宠和键盘组件的选项在「宠物小窝 → 桌宠设置」。

- **进程管理**（`ProcessControl.Level`）：分普通、系统、关键三级。关键进程（结束会蓝屏或重启，如 `lsass`、`csrss`、`svchost`）不提供结束，`Kill` 里再拦一次；系统进程单独警告，只结束自身，不连带子进程。失败要说明原因。鼠标在列表上时不重新排序，避免点错行。
- **快速启动的文件夹**存成 `Kind: "App"` 加 `IsFolder: true`，旧版本照样能打开。
- **文件夹检查**（`PathCheck`）：绝对路径、盘符存在、可写入。用“申请写入权限”的方式检查最近的上级文件夹，不创建任何东西；网络路径最多等 3 秒。安装位置两边的引号在 `Arp` 读取时去掉。
- **主窗口**记住大小、位置和最大化（`WindowPlacement`）；上次的位置不在现有屏幕上时居中打开。“设置”和“关于”固定在侧栏底部（`IsPinned`）。

**请用户点 star**（`StarReminder`、`StarCheck`、`Views/Shell/StarDialog`，2026-12-27）

- **什么时候问**：首次使用后随机 1–2 天问第一次；之后从问的那天（也就是最后一次使用）起，随机隔 2–5 天再问（间隔由用户定）。日期存在设置里，重启不重算；电脑时间出错、日期排到 5 天以后时重排。
- **怎样不打扰**：打开应用 5–15 分钟后才看是否到期；只在主窗口位于前台、没有安装任务、没有别的弹窗、没有新手引导时弹出，否则下次再看。只有“稍后提醒我”，没有永久关闭（用户定的）；查到点过就不再问。
- **怎样检查**：读 `GET /users/<用户名>/starred`，不用登录；仓库按编号比对，改名也认得；早于仓库建立时间的 star 不往下读。`GET /repos/…/stargazers` 从 2026 年 7 月起只给仓库的管理者和协作者看，所以不用。
- **查不到的情况**：资料设为私密的人，GitHub 返回空列表，和“一个都没点过”分不清，只能如实说明，这些人会一直被问到。用户名没有验证是不是本人。等有了 GitHub 登录，再用 `GET /user/starred/…` 准确判断。
- **隐私**：只在用户点“检查”后才联网；填过的用户名存在本机，下次到期时先查一次，点过了就不弹。

### 18.2 网络工具

- **页面结构**：标题下一行标签页（Ping / 性能 / 站点 / 端口）。每页自上而下为：一排带标签的输入框与唯一的主按钮（回车等同点击）、结果指标卡、结果区。结果区左上角一行状态文字（提示、进行中、结论或错误），右上角复制与清除。
- **Ping**（`NetProbe.PingAsync`）：使用 `System.Net.NetworkInformation.Ping`，不经过命令行；每秒一次，超时 4 秒。指标为收发次数、丢包率、最短 / 平均 / 最长耗时。
- **站点安全测试**：一次 GET，指标为状态码、响应时间、HTTP/HTTPS、安全响应头个数（HSTS、CSP、X-Content-Type-Options、X-Frame-Options、Referrer-Policy；CSP 的 `frame-ancestors` 可代替 X-Frame-Options）。下方先列这几项，再列全部响应头。
- **端口扫描**（`PortScanner`）：TCP 连接扫描，最多 100 个并发。无响应的端口重试一次。关闭 Windows 对被拒连接的自动重试（`SIO_TCP_INITIAL_RTO`），否则关闭的端口约 2 秒才返回，会被误判为无响应。
- **性能测试**（`PerfTester`）：客户端达到时长或发送上限后自动停止，避免遗忘的测试持续占用网络。UDP 只统计发送量，实际送达以接收端为准。
- 目标支持 IPv4、IPv6 与主机名，输入校验不接受其他字符。

### 18.3 键盘状态组件

**监听与隐私**

- **监听方式**（`KeyboardMonitor`）：Raw Input（`RIDEV_INPUTSINK`），不使用键盘钩子，因此不会延迟、修改或拦截输入。
- **数据最小化**：按键只转换为大致位置（`KeyLayout.PlaceOf`），外加一个只会递增的临时编号（`KeySpots`），让连续敲击的同一个键落在同一个键帽上。松开 3 秒后按键和编号一起丢弃，下次重新随机。不写出文字的键（Ctrl、Win、Alt、Shift、回车、方向键等）对应固定的键帽；字母、数字和标点只分左中右和上下两半，中间一排由两半共用，每块至少 7 个键、4 个键帽。位置刻意不再细分，编号也刻意不长期固定：否则旁人看得够久，就能从亮起的位置猜出内容。已知代价：3 秒内重复的键（例如叠字母）看得出是同一个键。仅在用户单独确认「用文字显示按下的键」后才产生键名，显示约 1 秒后消失。
- **空闲判断**（`UserPresence`）：只向 Windows 查询距上次输入的时间。鼠标只读取当前位置，用于眼睛朝向和绕圈判断，不保存。
- **松开检测**：每 250 毫秒核对仍被视为按住的键，避免因管理员窗口切到前台而漏掉松开事件。
- **不抢焦点**：窗口使用 `WS_EX_NOACTIVATE`，点击或拖动时不影响正在输入的程序。

**桌宠**

- **小键盘**（`KeyboardBoard`）：朝向桌宠，因此用户左手的键在画面右侧。四排：靠桌宠的一排中间是空格，两侧是 Ctrl、Win、Alt 等；上面三排的最外侧是 Shift、Caps、Tab、回车、退格，中间留给字母和数字。每次按键压下对应位置的一个键帽，正在使用的同一个键始终是同一个，不同的键尽量分开；按住时保持，松开后弹起；至少压下 110 毫秒，还没弹起又被敲时先抬高再落下，快速连击也看得清每一下。
- **动作**（`PetActs`）：每个动作都是「时间 → 姿势」的纯函数，便于逐帧检查；`PetFigure` 只负责画出姿势。新增动作只需加一个函数。
- **点击互动**（`PokeRhythm`）：按点击频率依次为打招呼、怕痒（连续 3 次）、生气（7 次）、晕倒（13 次，4 秒内不再反应）；间隔超过 1.6 秒重新计数。移动未超过系统拖动阈值才算点击。
- **绕圈**（`CircleWatch`）：鼠标绕它连续转 2 圈时提醒，4 圈时晕倒；停顿超过 0.7 秒、掉头或离得太远则重新计数。
- **空闲安排**（`IdlePlan`）：20 秒后做小动作，55 秒后随机安排打瞌睡或出门，约 12 秒的点头瞌睡之后入睡；15 分钟后停止一切动画。任何输入都会重新安排。
- **就寝时间**（`Bedtime`）：默认开启，按电脑本地时间 23:30–06:00，可在「宠物小窝 → 桌宠设置」里关闭或改时间，可跨零点。
  - 到点后戴上睡帽睡觉，优先于其他一切状态：打字、点击、绕圈、音乐和出门都没有反应，也停止读取声音。键盘帽和锁定指示照常工作。
  - 仍在用电脑（2 分钟内有输入）时，每 8–12 分钟说一句梦话催用户休息；全屏视频、游戏、演示时不说。台词场合为 `bedtime`，`{time}` 替换为当前时间。
- **出门**（`PetTripWindow`）：独立的透明小窗，有离开、在任务栏上沿散步、从下方探头三种。会飞的（`flies`）飞去飞回；其他的跳到任务栏上，小跑，离开时躲到任务栏后面，回来时蓄力一跃。每种写成按帧等待的顺序脚本，召回会中断它，最后总是回到键盘前。打字时立即返回；只动鼠标时，在散步或探头的桌宠先看你约 6 秒，可以点它。全屏视频、游戏、演示和锁屏时不出门（`SHQueryUserNotificationState`），也可在设置中关闭。
- **台词**：`pet.json` 的 `pet.say.<场合>.<序号>`；新增台词只需按序号在三种语言中各加一条。只属于某只桌宠的台词写在它自己的文件里。
- **性能**（`FrameLoop`）：快速动作用显示器刷新率，眼睛 30 帧，睡觉 15 帧，静止 2 帧；没有变化时不重绘，因为透明窗口的开销主要在重绘。系统关闭动画效果时只切换静态姿势，也不出门。

**已知限制**

- 以管理员身份运行的窗口在前台时可能收不到按键；远程桌面（mstsc）在前台时会接管键盘，本机收不到按键；独占全屏的程序会盖住组件；未签名的程序可能被杀毒软件或反作弊软件提示。
- 内置桌宠均为本项目自绘的矢量图形，不含第三方素材；猫头鹰来自产品标志。

### 18.4 打字测速

- **测试**（`TypingTest`）：从第一个字符开始计时。中文按每分钟正确字数，英文和德文按每 5 个正确字符算一个词（WPM）。改正过的错误仍计入正确率。
- **输入法**：组字期间文本框里是未完成的拼音，`TypingTestView` 等到上屏后才交给测试；粘贴和拖放被禁用。
- **实时速度**（`TypingMeter`）：只用按键时间计算，不含快捷键和控制键。按键数无法得知输入法产出了多少汉字，因此中文界面显示「键/分」，不冒充「字/分」。

### 18.5 桌宠面板

- 与 `Ctrl+K` 使用同一套搜索条目（`CollectSearchEntries`），使用场景之外的页面同样先说明（§19）。需要主窗口的条目会先恢复主窗口。
- 点击别处、按 `Esc` 或执行任意一项后关闭。

- **快捷方式**（`PanelShortcuts`）：第一个“打开主界面”和最后一个“设置”固定，中间最多 6 个由用户决定，只存键名（页面 `nav.*`，软件 `app:<id>`）。能加入的只有当前可见的页面和已安装的软件；页面被隐藏或软件被卸载后不再显示。
- **调整**：长按 450 毫秒进入编辑状态，可拖动排序、点 ✕ 删除；右键菜单提供前移、后移和删除，键盘也能用。搜索结果右侧的 + 或 `Ctrl+Enter` 加入，再按一次移除。
- **软件**：搜索结果写明“已安装 / 未安装 / 检测中”。软件快捷方式直接启动软件，不弹出主窗口；启动失败才打开它的详情页。

### 18.6 AI 额度

| 服务 | 方式 |
|---|---|
| Claude Code | 运行官方程序 `claude -p /usage`，解析其文字输出；套餐取自 `claude auth status --json` 的 `subscriptionType`，其余内容（邮箱、组织）不读取 |
| Codex | 官方 `codex app-server` 的 `account/rateLimits/read` |
| Antigravity | 官方 `agy usage --output-format json`，Gemini 与 Claude/GPT 两组模型各有 5 小时和每周两项；套餐取自官方状态栏数据的 `plan_tier`（见下） |
| DeepSeek / Kimi / OpenRouter | 官方余额接口，使用用户自己的 API Key |

- **为什么不直接读登录令牌**：Anthropic 的条款禁止第三方软件收集或转用 Claude 登录凭据，Antigravity 的条款也禁止在官方程序之外使用其令牌。因此只询问已安装的官方程序。
- **Antigravity 的套餐**（`AntigravityPlan`）：`agy usage` 不含套餐名，官方只在自定义状态栏命令的输入里给出。因此在隐藏的终端里开一次 `agy --settings session.json`：这份设置只对那一次有效，不改用户的设置，不输入任何内容，不产生对话。状态栏命令只写下 `plan_tier`，其余（含邮箱）丢弃。读到就结束进程，最多等 20 秒，12 小时内不再读；读不到时只显示额度。命令行没有公开的多配置目录，所以只查当前登录的账号。
- **显示**：进度条统一表示剩余百分比。余额类账号同时显示剩余、总额、已用金额和占比。
- **分级颜色**：按界面上显示的整数百分比分档，颜色与数字不会矛盾。判定只在 `QuotaLevels.Of`，颜色只在 `App.xaml` 的 `QuotaBar` / `QuotaText` 两个样式，页面和桌宠面板共用。颜色的阈值固定，不提供设置项；桌宠的提醒线可以设置，两者无关。

  | 剩余 | 级别 | 进度条 / 文字画刷 |
  |---|---|---|
  | 51% 及以上 | 充足 | `OkFill` / `OkFg`（绿） |
  | 20%–50% | 偏紧 | `CautionFill` / `CautionFg`（黄） |
  | 19% 及以下 | 告急或用完 | `FailFill` / `FailFg`（红），轨道为 `FailBg`，0% 的空进度条也看得出 |
  | 服务没有返回用量 | 未知 | 空进度条 / `TextSecondary`，文字为“剩余未知”，面板显示“—” |

  `*Fill` 只用于进度条，对卡片底色的对比度至少 3:1（浅色主题下对灰色轨道约 2.7:1）；文字用 `*Fg`，至少 4.5:1。`CautionFg` 是黄色，其他页面的警告仍用琥珀色的 `WarnFg`。颜色之外始终保留百分比文字。
- **余额的总额**：OpenRouter 直接返回总额。DeepSeek 和 Kimi 只返回余额，总额取本应用记录到的最近一次充值后的余额（余额变多即视为充值，见 `SeenBalance`），也可由用户设置。
- **面板**：桌宠面板只列出已查到数据的账号；未登录、Key 无效等问题只在「AI 额度」页说明。临时断网时保留上次的数据。
- **多账号**：命令行工具以配置目录区分（`CLAUDE_CONFIG_DIR` / `CODEX_HOME`；Antigravity 只有当前登录的账号），其余以 API Key 区分。
- **时机**：打开页面或面板时查询，5 分钟内不重复。后台查询只在用户开启“让桌宠帮你盯着”（`QuotaWatch`，默认关闭）后进行。
- **桌宠提醒**：`QuotaGuard` 每 15 秒看一次是否该查：平时间隔 15 分钟，有额度距提醒线 15 个百分点以内时 5 分钟，某项额度重置后 1 分钟；超过 10 分钟没有输入时不查。`QuotaWatch` 决定说什么：降到提醒线、只剩 5%、用完各说一次，回到提醒线以上 10 个百分点算恢复；每个账号每次只说最严重的一项。记录只在内存里，重启后仍低于提醒线会再说一次。
- **怎么说**：先说宠物自己的台词（`quotalow` / `quotagone` / `quotaback`），再逐句报账号、剩余和重置时间。桌宠不在、睡觉或暂停时改用系统通知；全屏时先留着，说之前若该额度已重置则作废。
- **重置时间**：Codex 给出时间戳；Claude Code 给出“Dec 23, 11:40pm (Europe/Berlin)”，由 `AgentQuota.ParseReset` 换算成本地时间。没有写明几点时不换算，只显示原文，不猜倒计时。
- `/usage` 的输出是给人看的文字，格式可能随 Claude Code 版本变化；认不出时原样显示第一行。

### 18.7 桌宠文件与宠物小窝

- **一只桌宠 = 一个 `.pet.json`**（`PetDesign`）：部位由应用统一驱动，文件只决定长相和台词，所以任何桌宠都会全部动作，新增动作也不用改文件。格式说明见 [Desktop-Pet-zh](wiki/Desktop-Pet-zh.md)。内置桌宠用同一种格式，嵌入程序集。
- **性格**（`PetTemper`）：话多、好动、爱睡、耐心四个倍率加偏好的小动作，只调整已有行为的概率、间隔和阈值，不新增分支。某个场合有两条以上自己的台词时，只说自己的，避免出戏。
- **为什么不支持插件或 XAML**：两者都能运行任意代码，而桌宠文件会在陌生人之间流传。矢量数据足够表达外形，也便于在 PR 里审查。
- **校验**：文件 ≤ 128 KB、图形 ≤ 160 个、单条路径 ≤ 6000 字符，图形不得超出画布太多；错误信息指出具体位置（如 `parts.body[2].fill`）。
- **宠物文件夹**（`PetLibrary`）：`<数据目录>/pets`。监视文件变化，保存后立即重画，作者不需要重启。id 重复时先到先得，内置 id 不可占用；所选桌宠不存在或损坏时使用猫头鹰。
- **大家的作品**（`PetCommunity`）：读取本仓库 `pets/index.json` 和其中列出的文件，只在用户点击时联网，没有后台检查。只接受合规的文件名，读不懂的跳过。投稿走 PR，`pets.yml` 自动校验；没有服务器、账号、评分和付费。
- **扩展格式**：新增可选字段不改 `format`；旧版本读不懂的变化才把 `format` 加 1，旧版会提示需要更新。

### 18.8 听音乐

- **采集**（`MusicEar`）：每秒看一次输出设备的音量表，有声音才打开 WASAPI loopback，安静 8 秒后关闭，避免长期占用音频流、耗电或妨碍系统睡眠。暂停、隐藏、全屏或离开 15 分钟后停止。
- **判断是不是音乐**（`MusicSense`）：看四个量——节拍的规律程度、音高停住的比例、停顿的比例、音高变化的比例。说话的音高一直在滑动且有停顿，嗡嗡声没有变化，因此不算。与音量无关。约 5 秒得出结论。确认后改用更宽松的条件维持：人声段落会让节拍变模糊，但不像说话那样有停顿。
- **节拍**：起音强度的自相关得到速度，再对齐拍点；拍数连续递增，小偏差慢慢修正，大偏差持续出现才采信，动作不会跳。同一段鼓点常常配得上两种速度（如 125 和 84），所以按最近约 20 秒的累计得分选，已认定的速度有 20% 优势；比较前把起音曲线稍微平滑，否则落在两个采样点之间的速度会吃亏。安静段落听不出拍子时沿用这首歌的速度。
- **情绪**（`MusicMood`）：由三个量决定。
  - **活跃度**：低频（底鼓）和高频（镲片）每秒有多少次明显的重音；声音连成一片时改看 3 kHz 以上的能量占比。不看音色亮度：弦乐和气声会让慢歌显得很亮。
  - **明暗**：主要看大小调（约 15 秒内各音级的强度与 Krumhansl–Kessler 调性模板的相关；泛音降权，否则明亮的小调会被听成大调）。速度权重很小，因为慢歌里的快音符常让速度翻倍。
  - **人声**：中频起伏多但不成重音，即以演唱或弦乐为主。

  | | 明亮 | 阴暗 |
  |---|---|---|
  | 活跃 | 欢快 | 激昂 |
  | 舒缓，以演唱为主 | 感伤 | 悲伤 |
  | 舒缓，器乐 | 平静 | 悲伤 |

  舒缓的抒情歌即使是大调也不算欢快，因为写离别的抒情歌很多用大调。取约 10 秒的平均，副歌加了鼓也不会突然变成欢快。音乐开始约 10 秒后给出结果，开头 25 秒内可以较快修正，之后要连续 12 秒一致才改变，安静段落里要 24 秒：它听起来像另一种情绪，其实还是同一首歌。
- **纠正情绪**（`SongMoods`）：用户在宠物小窝或右键面板点出正确的情绪后，以后听到这首歌直接使用，不再猜。
  - 歌名（`SongTitle`）先问系统媒体控制（SMTC）；网易云音乐不向系统报告，改读它的窗口标题“歌名 - 歌手”。支持新的播放器只需在 `Players` 加一行。
  - 只在播放音乐，且纠正过歌曲、桌面上的宠物有喜欢的歌或相关界面打开时才读歌名。`song-moods.json` 只存“歌名 - 歌手”的 SHA-256 指纹（截取 12 字节）和情绪，最多 2000 首；歌名不写入日志。
  - 读不到歌名时，纠正只对正在播放的这一次有效。读到换歌时，情绪从头判断。
- **喜欢的歌**：每只宠物一份歌单（`PetRecord.Songs`，最多 100 首），存用户自己加入的“歌名 - 歌手”，因为要列出来管理；只在本机，不写日志，随宠物存档备份。比对用同一种指纹。桌面上的宠物有喜欢的歌时，播放期间也会读歌名。
  - 听到时（`KeyWidgetWindow.HearSong`）最多等 12 秒让情绪明确，再做一次惊喜动作：悲伤和感伤的歌用 `Touched`，其他用 `Favourite`；打字时手留给键盘。同一首歌循环或暂停后继续不再重复，换过别的歌再回来才算新的一次。
  - 亲密度和日记每天只算第一次（`PetCare.HearFavourite`）。
- **段落**（`SongSections`）：按响度、起音密度和高频占比，把一首歌分成主歌、副歌和安静段。只和同一首歌里的其他段落比，换歌清零。一段至少 8 秒；拿不准时算主歌，所以一开头就是副歌的歌要到第一次变化后才分得清。
- **动作**：姿势在 `PetActs`（纯函数），哪种音乐配哪些舞在 `Dances`，什么时候换由 `MusicFlow` 决定；打字时只点头，手留给键盘。一支舞跳满 16 拍且至少 7 秒，在小节开头换，新旧混合 4 拍。情绪、活跃度或段落变了，只要新的一组里也有现在这支舞，就接着跳；没有时，跳满 8 拍、4 秒后的下一个小节再换。舞按离悲伤的远近分四级（`Dances.Height`：悲伤、安静、轻晃、活泼），一次只走一级，中间补一支过渡舞（平脸点头、闭眼轻晃）；换表情时闭一下眼。悲伤或感伤满 15 秒才掉泪，只从小节开头开始；台词等舞跳到那种情绪再说，用户手动纠正的除外。副歌更大、安静段更小，幅度每秒最多变 10%。活跃度取约 6 秒的平均。追赶拍点时最多快慢 20%。播放期间不打瞌睡、不出门。
- **停止和切歌**（`MusicFlow`，不含界面的状态机，时间由外部给出）：分清暂停、一首播完、切歌和播放结束。暂停时一两拍内慢下来，约 10 秒后才摘耳机；播完做一个收尾动作；切歌先竖起耳朵听，情绪确定前只轻轻点头；连续切歌最多说一句。`PlayerWatch` 只读播放器的状态、进度和换曲信号，不读歌名；没有信号时按声音判断（网易云音乐就不向系统报告状态）：静音算暂停；还有声音、只是不像音乐时，再跳 8 秒，播放器说在播放则 20 秒。
- **限制**：情绪只从声音推测，不理解歌词，欢快曲调配悲伤歌词时会判错；大调写的甜蜜慢歌也会被当成感伤；规则用合成音乐、三首 MIDI 曲子和少量真实歌曲校准，没有在带标注的真实歌曲库上测过准确率。没有明显节拍、速度自由的安静独奏可能认不出；节奏规律的铃声会被当成音乐；速度可能认成一半或两倍，仍踩在拍子上。

### 18.9 照顾桌宠

- **原则**：陪伴，不是负担。没有死亡、生病和连续签到，离开多久都没有惩罚；系统通知默认关闭，全屏、演示和就寝时间不打扰。
- **两层数据**（`PetCare`，`pet-care.json`）：关系跟着宠物（`PetRecord`：饱腹、水分、心情、亲密度、零食库存、已知口味、日记），相伴天数和打字计数跟着用户（`PetHousehold`）。存档先写临时文件再替换；坏一项只丢一项；整份读不懂时用最近的备份（`data/pet-backups/`，每天一份，留 7 份），并在宠物小窝里说明（`PetTrouble`）。不认识的字段和条目原样留在文件里，新旧版本来回换也不丢。
- **变化**：只有桌面上的那只会变，且只算组件可见、未暂停、3 分钟内有输入的时间。约 4 小时有点饿，约 2 小时有点渴，最低停在 20。休息的宠物每小时恢复 25，不写存档，读取时按离开的时间计算。
- **亲密度**：五个阶段（0 / 30 / 100 / 250 / 500），每个阶段 4 级，共 20 级（`PetCare.Levels`），由总分算出，不另存。阶段越高，被拎起来越不慌。分值和间隔集中在 `PetCare.Rules`；增加没有每日上限，摸头、打招呼、拎放、转圈圈各 30 分钟计一次。每天最多 −10，扣分只来自主动惹它（戳烦、反复拎、摸太久、摇晕、拒绝后还一直喂），不会退回上一级；认识的头三天戳它不扣。升级时有小动作并写进日记，跨阶段只写阶段那一条。每次变化连同原因写进 `PetRecord.Bonds`（最多 400 条），更早的按天合并成净值（`BondDaySums`），显示在月历上。来往记录一次看一天，可按月历跳转，不设筛选。第一次见面的宠物带有老朋友亲密度的 10%（最多 20，不占当天上限），避免换宠物等于从零开始。
- **拒绝**：饱了或不爱吃时先礼貌拒绝；3 分钟内超过 `2 × 耐心` 次就会烦。
- **摇晕**（`PetCare.Whirl`）：好动 ≥ 1.5 或到了「信赖」阶段，当成游戏；10 分钟内再来一次，或其他宠物，算不舒服。
- **心事**（`PetNeed`）：低于阈值时写一次日记，回升 10 分以上才算好转、可以再写；同一种每天最多一条。提醒由 `KeyWidgetWindow.Remind` 发出，带宠物头像（`PetPortrait`），点击打开零食柜。
- **打字快**：`TypingMeter` 持续 5 秒超过 300 键/分时惊叹，12 分钟内不重复；刷新 `FastestTyping` 才写日记。超过 420 键/分，或快速打字连续 20 秒，它会看晕（`PetCare.Faint`，25 分钟内不重复）：醒来按性格的比例（耐心、贪吃、好动）给亲密度 +2、一份零食或好心情，每天最多两次，免得有人为了奖励乱敲。只用速度，不知道按了什么键。
- **名字**（`PetWords`）：宠物的名字在 `PetHousehold.Names`，对用户的称呼在 `PetHousehold.UserName`，所有宠物共用，随宠物存档备份。台词和日记里的 `{me}`、`{user}` 在显示时替换；没填称呼时，招呼用的 `{user}` 连同标点一起省掉。约三分之一的台词会带上称呼，不会句句都叫。
- **熬夜提醒**（`NightWatch`，默认关闭）：“就寝时间不打扰”的唯一例外。就寝时间里连续用电脑 30 分钟后，它惊醒、满屏飞一圈再催你睡，之后隔 20、15、10 分钟再催。全屏、演示、暂停、隐藏、拎着时不出现；关了“出门”或系统动画时只说话。右键面板可选“今晚别催了”。
- **熬夜统计**（同一个类，存在 `PetHousehold.Nights`，只在本机）：只看有没有操作电脑，`MainWindow` 每 20 秒看一次，不新增键盘监听。用满 30 分钟算“熬夜”；从头到尾没有一次 2 小时以上的离开算“熬穿”，不再算熬夜。跨零点算同一晚，睡眠和关机算离开；一晚按它开始时的就寝时间算，结束后才计数，时间被调回也不重复计。
- **吵醒**：就寝时间里拎着使劲摇会吵醒它：亲密度 −2、心情下降，写进日记（`woken`），计入每天的扣分上限；认识的头三天不扣亲密度。轻轻挪动不会醒。
- **做梦**（`PetDreams`）：一晚一到两个，和当天的事有关，没有特别的事时用通用的梦。先定下梦再显示，睡着时的气泡和早上的日记出自同一个梦。以早晨的日期命名，重启或时间被调回都不会重复。
- **外出见闻**（`PetOutings`）：出门回来有 60% 的机会遇到事：带回食物（只会是它吃的）、吃饱、喝足、玩开心、遇到朋友、淋雨、走累。所有宠物合计每天最多 3 次；状态最低仍是 20，不扣亲密度。退场和中断的出门不算。
- **每日任务**（`DailyTasks`）：每天最多 3 个，完成一个得 1 份零食，过期不惩罚、不计连续天数。页面只用 `AppEvents.Report` 报告发生了什么，是否完成只由 `DailyTasks` 判断；加任务 = 一个事件、一行 `DailyTask`、三语各一句、一处报告。只出当前做得到的（页面可见、确有更新、还没配置过），中途做不到就悄悄换掉。定时备份不算。
- **热量**（`Snacks.Nutrition`）：每种食物恢复 6%–30% 饱腹。每种最多 20 份；旧存档里超过的保留。互换按饱腹价值计算，除不尽的部分作废；没上过桌面的宠物不能把零食换给别的宠物，否则每只新宠物都能白送一份。
- **定时补给**（`PetCare.CheckSupply`）：每 3 小时 1–3 份，关机也算，最多攒 2 次。时间被调回时重新计时，已经发过的那段不再发。
- **零食来源**：每天第一次见面 3 份，每 1500 次按键 1 份，打字测速 1 份，加上定时补给。都经过 `PetCare.Earn` / `Stock`，以后增加来源（如账号）只需再调用一次。按键只计次数。
- **菜单**（`PetDesign.Menu`）：每只宠物的文件写明它这个物种吃什么（3–6 种），库存、补货、喂食和面板都只用菜单里的食物。所以猫头鹰柜里不会有种子，补货也不会浪费在吃不了的东西上。没写进存档的食物视为初始的 4 份，没见过面的宠物不必建档。食物在 `Snack` 登记，图在 `SnackPicture`，名称在 `pets.snack.*`；内置菜单参考真实食性，测试按物种核对。
- **口味**（`PetDesign.TasteOf`）：来自文件的 `tastes`，只能从菜单里选，没有写就由 `id` 固定推出。不爱吃的不扣库存。
- **拎起**（`Dangle`）：按住身体拖动时，窗口每帧移动，让鼠标始终在它怀里（`PetFigure.GripY`）；身体是以这一点为轴的阻尼摆，由鼠标的水平速度带动。0.7 秒内连续换向 7 次算摇晃。系统关闭动画效果时退回普通拖动。
- **喂食**：从面板拖出时，面板变透明但继续持有鼠标捕获，零食由 `PetTreatWindow` 跟着鼠标显示，在离嘴 95 个单位内松手才算喂到；否则放回仓库。点击或键盘操作直接喂。
- **抚摸**（`StrokeWatch`）：不按键的鼠标在身上往返至少两次、总长 130 个单位；停顿超过 0.6 秒重新计算。效果每 5 分钟计一次。

- **退场**（`PetTripWindow.Farewell`）：关闭按钮和托盘退出都先经过 `MainWindow.SayGoodbye`。主窗口立刻隐藏，桌宠从当前位置离场，结束后才真正关闭，最长等 6 秒。没有可见的桌宠、暂停、全屏或演示、系统关闭动画、系统关机、自动更新和重置时直接关闭；再次退出或点桌宠也立即关闭。方式由宠物文件的 `farewell` 决定，就寝时间一律睡着淡出。

**宠物小窝的界面**

- **舞台**（`PetCarousel`）：一次只看一只，邻居在两侧缩小变淡，首尾相接。箭头、拖动、点邻居、方向键和 Home / End 都能切换；看到谁不等于选了谁，出场要点按钮。背景用宠物的主色（`PetDesign.Tone`，取身体第一块颜色），透明度低，保证文字对比度。只有中间那只会动，页面看不见时停止。
- **状态**：三个环（`RingGauge`，套在 `ProgressBar` 模板里，读屏可用），下面用文字说明，不只靠颜色。到 92（`PetCare.Full`）显示“吃不下啦 / 喝饱啦”，此后再喂会被拒绝；悬停显示数值和还能吃几份。
- **日记**（`PetJournal`）：存档只记事件（`DiaryEntry`），文字在显示时由宠物的 `diary` 生成，所以换语言或作者改稿后旧日记也会更新。一天写不下时按实际排版高度接到下一页，最新一页的末尾总是此刻的心里话。平常的小事（摸头、打招呼、搬动、喝水）每天各记一次，第一次发生的那天只写“第一次”；`musing` 和 `incident` 按相处时间随机出现（约 50 到 130 分钟一条，每天最多四条），近期用过的句子不重复。翻页时把旧页拍成图片，绕装订处收窄并加阴影，0.5 秒翻完；系统关掉动画时直接换页。超过 400 条时，旧的月份移到 `pet-diary/<宠物>/yyyy-MM.json`：先写好归档再从日记里去掉，重复的合并，读不了的归档不覆盖。“第一次……”记在 `PetRecord.Firsts`，不受归档影响。每种事件有几句话轮换（`DiaryEntry.Variant`）。正在看旧页时，新内容不会把人翻走。纸张颜色在 `ThemeManager` 的 `Paper*`；手写字体按语言选择，缺字体时退回界面字体。
- **样式**集中在 `Views/Tools/PetHouse.xaml`：面板圆角 16，主按钮和箭头至少 44 高，间距取 4 的倍数。系统关闭动画时，切换、翻页和环都直接到位。

## 19. 使用场景与新手引导（FR-21）

取代原来的开发人员模式开关。代码里叫 `UsageLevel`，界面叫“使用场景”。

| 规则 | 说明 |
|---|---|
| 三级 | 日常使用 `basic`、系统维护 `standard`、开发与运维 `full`，后一级包含前一级。页面的级别写在 `MainViewModel.BuildNav`，软件分类的级别写在 `UsageLevels.OfCategory`；未列出的新分类按 `full` |
| 常用工具 | 清单里标了 `"everyday": true` 的软件（压缩、截图、网盘等）不论分类，在“日常使用”里也显示 |
| 没有程序可启动 | 清单里标 `"noLaunch": true`（运行库），不显示“启动” |
| 勾选 | 用户自己勾的和取消的都记住（`SoftwareTicks`），没动过的按场景预选；已安装的不预选，装完或卸载后取消勾选。看不到的软件不计数也不安装，除非用户在“只看这一次”或套用方案时明确选了它 |
| 不是权限 | 只决定显示什么，不授予也不限制任何系统权限，不能当作安全保护 |
| 首次打开 | 欢迎弹窗之后询问；预选“日常使用”，跳过或关闭也是它。确认后开始导览 |
| 升级 | 原来开着开发人员模式的记为 `full`，其余记为 `basic`，不弹窗 |
| 选择弹窗 | 每级列出页面和软件分类（取自导航和清单，不另写一份），“开发与运维”用警示色写明后果。它取代原来的开发人员模式二次确认 |
| 隐藏的功能 | 侧栏底部显示数量；`Ctrl+K` 输入关键字可找到，打开前说明用途和风险，可只看这一次或切换场景 |
| 使用中 | FTP 服务端、DDNS 监听、剪贴板同步在运行时，页面保留并标“使用中”（在切换场景和启动时判断） |
| 导览 | 依次打开本级的主要页面，卡片放在右下角；只翻页，不点击任何按钮；← → 翻页，Esc 结束 |
| 托盘 | 终端、服务、FTP、DDNS 菜单只在“开发与运维”显示，环境变量从“系统维护”起 |

验证：`UsageLevelTests`（升级规则、分类级别、每个隐藏页面都有说明文案、导览翻页）。

## 20. 磁盘清理（FR-22）

引擎在 `OwOWinDeployer.Core/DiskClean`，页面是 `DiskCleanView`。原系统维护页的“垃圾清理”并入此页。

| 规则 | 说明 |
|---|---|
| 流程 | 扫描 → 勾选 → 确认 → 删除，不进回收站；没有后台或定时清理 |
| 默认勾选 | 只有 `Safe`（自动重建）。`Redownload`（要重新下载或编译）和 `Personal`（历史、回收站、本地 Maven 仓库、Windows.old）默认不勾，`Personal` 在确认框里单独点名 |
| 目录链接 | 统计和删除都不穿过 junction / 目录符号链接；缓存根目录本身是链接时照常处理（缓存被挪到别的盘） |
| 保护路径 | 盘符根、用户目录、Windows、Program Files 及其上级一律拒绝清空（防环境变量写错） |
| 时间下限 | 临时目录和历史记录只处理超过指定天数的文件，创建时间和修改时间都要早于下限 |
| 缓存位置 | 优先读 `npm_config_cache`、`NUGET_PACKAGES`、`GRADLE_USER_HOME`、`CARGO_HOME`、`HF_HOME`、`CLAUDE_CONFIG_DIR`、`CODEX_HOME` 等环境变量 |
| 项目产物 | 要有旁边的项目文件作证（`*.csproj`、`Cargo.toml`、`package.json` 加锁文件或 git 仓库等）；git 跟踪了其中任何文件就不列出；删除前重新判定一次 |
| 已装软件 | 跳过 AppData、Program Files、工具目录、编辑器扩展目录和解包应用的 `resources`，避免删掉程序自带的 `node_modules` |
| Agent worktree | 只认 `.claude` / `.codex` / `.cursor` 下的 `worktrees`；有未提交改动、有别处找不到的提交或被锁定的不可选；删除走 `git worktree remove`（不带 `--force`），分支保留 |
| 扫描用 git | 关闭 `core.fsmonitor` 和 hooks，避免被扫描仓库的配置执行命令 |

新增一个缓存项：在 `CacheCatalog.Build` 加一条，并在三语 `diskclean.json` 补 `clean.item.<id>.name/desc`。验证：`DiskCleanTests`。

## 21. 发行版一键部署（`github-setup`，FR-23）

用于“以 GitHub 发行版压缩包发布、自带安装命令”的程序。首个条目是 OwO! Host（`owo-host`）。实现：`GithubSetupInstaller`，清单字段见 `InstallSpec`。

| 步骤 | 规则 |
|---|---|
| 安装 | 取 `repo` 的最新发行版 → 下载匹配 `asset` 的包和 `sums` 清单 → SHA-256 不一致或清单里没有就拒绝运行 → 解压到临时目录 → 运行 `run`（参数 `args`）→ `detect.path` 存在才算成功 |
| 条件参数 | `requires` 指向的文件不存在时改用 `fallbackArgs`（没装 VMware 时 `-manage-vmrest` 会让安装失败） |
| 幂等 / 更新 | 已是最新就什么都不做；旧版本运行已装程序的 `updateArgs`（OwO! Host 自行校验发行签名） |
| 卸载 | 把已装程序复制到临时目录再运行 `uninstallArgs` / `purgeArgs`：Windows 不能删除正在运行的文件 |
| 输出 | 含网址的行不显示也不记录：面板地址带登录入口 |

完整性校验只能发现下载损坏或被替换的单个文件；首次安装没有验证发行签名（.NET 没有内置 Ed25519），信任基础是 GitHub 发行版本身。验证：`GithubSetupTests`（假的 GitHub 和程序，不联网、不安装）。

---

## 22. 界面风格（FR-27）

同一套页面，两种外观。默认是**经典**，用户可以在「设置 → 外观 → 界面风格」或 `Ctrl+K` 里换成**清透**，随时换回。切换立即生效，不重启，不影响任何功能、数据和操作顺序。

### 22.1 结构

| 部分 | 位置 | 说明 |
|---|---|---|
| 颜色 | `Services/Infra/Skin.cs` | 每种风格一张表，各有浅色和深色 |
| 模板与尺寸 | `Skins/Classic.xaml`、`Skins/Clear.xaml` | 控件模板 `T.*`、圆角 `R.*`（以经典值命名）、小字号 `Fs.*`、窗口框架 `Shell.*`、字体 |
| 样式 | `App.xaml` | `MiniButton`、`Card` 等样式只有一份，模板和取值都用 `DynamicResource` 引用上面的键 |
| 应用 | `ThemeManager.Apply(主题, 风格)` | 替换皮肤字典和全部颜色；设置存为 `UiStyle`，空值或未知值按经典处理 |
| 主窗口 | `Services/Infra/WindowFrame.cs` | 清透版把页面画到窗口顶边，自绘最小化、最大化、关闭按钮 |

圆角超过高度一半时，WPF 会画成椭圆。小标签因此用 `b:Capsule.UpTo="{DynamicResource R.<经典值>}"` 代替 `CornerRadius`，固定高度的形状直接写高度的一半（`SkinTests` 会检查）。

WPF 里缺少一个键不会报错，控件只会丢失模板或颜色，所以由 `SkinTests` 保证两边的键一致、页面引用的键都存在。

经典版的取值原则上不改。例外都由用户看过后同意，`SkinTests` 检查颜色：

- 输入框、密码框和下拉框的边框（`FieldEdge`）加深到对比度 3 以上，输入框不另写边框颜色（2026-12-26）。
- 看过对比图后（2026-12-27）：按钮文字用按钮自己的颜色；主按钮为实底蓝，有悬停和按下反馈；勾选框和单选钮用自己的模板，跟随深浅色；滚动条用 `FieldEdge`；停用的控件为灰底淡字；密码框和输入框一样是圆角。
- 平时多半停用的按钮（侧栏的“后退”“前进”）标上 `b:Quiet.WhenDisabled="True"`，停用时只变淡，不变成灰块。

### 22.2 清透的规则

- **一种蓝**：实底蓝只给主按钮、勾选框、开关、分段选择和筛选标签；导航和页签选中时用淡蓝底、蓝字，加一条 3 px 指示条。浅底蓝也用于次要操作。橙色只用于提醒，红色只用于失败和删除。
- **玻璃给侧栏和卡片**：半透明，上沿亮、下沿暗，背后的环境光能透出来（`CardFill`、`CardEdge`）。环境光本身就是平滑的渐变，所以不需要再做模糊。菜单、下拉框、弹窗和浮在页面上的卡片不透明（`CardBg`），因为它们背后是文字。
- **字体**：西文用 Segoe UI Variable，中文用 Noto Sans SC（Windows 11 自带，有真正的中等字重）。没有时由系统自动回退；不要在字体列表里写雅黑，否则中等字重会被拉粗。等宽文字用 `MonoFont`。
- **深色不是黑色**：带蓝的深灰，越靠上的层越亮。
- **形状**：按钮为胶囊，输入框 10，卡片 18，侧栏 20。设置里立即生效的选项用开关，二到五选一用分段选择。
- **对比度**：正文和次要文字对卡片至少 7:1，彩色文字至少 4.5:1，控件边框和进度条至少 3:1，浅深两套都算，环境光最深的位置、以及叠在上面的玻璃也算。
- **动效**：悬停和按下约 0.1 秒，换页上浮 10 px、0.22 秒。Windows 关闭动画效果时不做换页动效。

### 22.3 邀请与试用

| 规则 | 说明 |
|---|---|
| 邀请谁 | 从旧版本升级、仍在用经典版的用户，在欢迎弹窗之后询问。规则在 `LookTrialViewModel.ShouldInvite` |
| 不邀请谁 | 新安装的用户（已有欢迎、使用场景和导览，对他们两种界面都不算新）；已经自己换成清透的用户 |
| 只问一次 | 弹出前就记为 `LookInviteSeen`，不管怎么回答、程序是否中途退出，都不再问 |
| 试用卡片 | 选择体验后立即切换并保存，右下角显示卡片：保留，或换回经典。在设置或 `Ctrl+K` 里换回也算回答。导览卡片在同一位置，导览优先 |
| 过渡 | 切换前给窗口拍一张图，盖在新界面上 0.45 秒淡出（`MainWindow.FadeFromOldLook`）。在设置里切换也一样；Windows 关闭动画效果时直接切换 |

弹窗和设置里的两张示意图共用 `Views/Shell/LookPictures.xaml`。

### 22.4 页面与文字（两种风格共用）

- **一页一句话**：标题下只写这页能做什么，不列功能清单，不写实现方式。技术细节只在出错或需要选择时出现。
- **空的地方要说明**：没有数据时用 `EmptyState`，写清以后会出现什么、怎么开始，可以带一个按钮。
- **铺满宽度**：同类卡片用 `FillGrid`，列数随窗口变化，尽量不在最后一行留空。
- **不无限拉长**：手动拖动窗口最宽 1440；最大化时页面最宽 1680 并居中。
- **开关表示现状**：启用和停用用开关，不用写着“禁用”的按钮。绿色标签只表示正在运行，前面带圆点；“已装”用中性色。
- **次要操作收进“⋯”**：每行最多一个直接操作，其余放进菜单（`MenuButton`），窄窗口也不会挤掉正文。
- **危险操作**：删除、覆盖、结束这类难以挽回的，用 `Dialogs.ConfirmDanger`：回车、Esc 和关窗口都等于取消，确认按钮写动作名，如“删除”“结束进程”。有几种做法时用 `Dialogs.Choose`。任务结束这类消息不弹窗，写在页面里。
- **共用样式**：重新读取整页用 `RefreshButton`；磁盘、内存的占用条用 `FullnessBar`，`Tag` 为真时变红；可以整行停用的选项，名称和说明用 `RowLabel`，跟着控件一起变灰。
- **不写死中文**：界面文字全部放进三语资源，`HardcodedTextTests` 扫描全部代码，例外要写明原因。切换语言后，已打开的页面也要跟着变。
- **右键菜单的字母键**：给 `MenuItem` 写 `b:MenuKey.Letter="R"`，菜单打开时按 R 就执行；列表里已有直接快捷键的，再写 `InputGestureText`，菜单右侧显示“R · F2”。三种语言用同一套字母，同一个菜单里不重复；菜单关闭输入法，灰掉和隐藏的项不执行。目前只有 FTP 的菜单用了，其他页面以后照此补上。
- **路径**用 `b:PathTextBlock`：放不下时从中间省略，保留文件名。
- **页面容器不接收键盘焦点**，否则跳转后会多一圈焦点框。
- **文字不能被切掉**：放不下就换行，或用省略号加提示。横向的 `StackPanel` 不会限制宽度，长文字旁边用 `DockPanel` 或 `WrapPanel`。德语最长，以它为准检查。

### 22.5 触屏

判断在 `Behaviors/TouchGestures.cs`（纯函数，有测试），接线在 `Behaviors/TouchInput.cs`，启动时对所有窗口登记一次，页面里不用另写。鼠标的操作和外观不变。

- **滑动**：`ScrollViewer` 的共用样式开启，只在能滚的方向上接手指；内层到底后交给外层；到头时窗口不回弹。终端用手指翻历史。
- **可点范围**：手指点在小控件旁边、44×44 以内时，算到最近的那个。触摸后列表、菜单和表格的行增高到 44（皮肤键 `Touch.Row`，平时为 0），一用鼠标就还原。
- **长按**（0.6 秒，松手时生效）：代替右键；没有菜单的控件显示它的悬停提示。
- **宠物**：横着划是摸，先往上或往下划是拎起；沿用鼠标的 `StrokeWatch` 和 `Dangle`。桌面组件的三个按钮触摸后留 5 秒。
- **屏幕键盘**：弹出时先滚动页面，不够再整体上移，让出输入框；收起后还原。
- **自己处理拖动的控件**（轮播、滑块、零食）设 `b:TouchInput.OwnDrag`，从它们上面起手不会滚动页面。
- **限制**：下拉框、右键菜单、搜索浮层里没有“旁边点按”和长按；紧挨着的控件可点范围仍是原大小；宠物面板要滚动时，快捷方式用长按菜单里的前移、后移排序。

### 22.6 有意不做的

- **不用 Mica**：它要求整个窗口铺玻璃，系统自己的标题按钮会从下面透出来，页面文字的对比度也会随壁纸变化。
- **不改桌面小组件和终端画面**：前者有自己的毛玻璃设置，后者由「终端特效」控制。清透版只去掉终端外圈的绿色辉光，因为它会在大圆角处露出方角。

验证：`SkinTests`、`LookInviteTests`（邀请条件、试用的三种结束方式）；改动模板后，用经典版对照改动前的截图，应当没有差别。
