# TODO — 待开发功能清单

> 下一轮集中开发的候选功能，按「投入产出比」分三档。完成后请勾选并补一句实现说明。
> 现状（v1.11.0）：M1–M6、磁盘清理和发行版一键部署均已实现；版本变化见 [CHANGELOG](CHANGELOG.md)。下面三档是早期清单，保留作记录。

## 进行中的计划

- [x] **头像和昵称在两台电脑间同步**：「我的设备」里单独开关，默认关；两边都改过时以后改的为准。2026-12-29 两台真机验收通过。

- [x] **粘贴传输在两端留下记录**：2026-12-29 两台真机验收通过。

- [x] **换回 2.1.0 会丢配对**：新开关另存在 `devices.profile.json`，`devices.json` 只写旧版认识的。2026-12-29 用 2.1.0 的代码读新版写的文件，配对还在。

- [ ] **剪贴板传文件**：在一台电脑上复制文件或文件夹，到另一台直接粘贴。
  - 做好的标准：A 的资源管理器里 Ctrl+C，B 的任意文件夹里 Ctrl+V 得到同样的文件；多选和文件夹都可以；大文件有进度，可取消；断线能接着传；不覆盖已有文件；有单独的开关。
  - 已做复制时传和粘贴时传（默认后者），2026-12-29 用户确认可用。重名跳过、取消和断线续传没有单独确认。

- [ ] **发送文件只有一个方向能传**：对方在现有连接上看到的地址连不回来（例如经 VPN 隧道访问局域网）时，文件传不过来，界面也不说原因。
  - [x] 代码：直接连不上时，经现有连接请对方反连过来；两条路都不通时，传输列表写明原因。
  - [ ] 两台电脑都装上含修复的版本后，实际验证两个方向。做好的标准：已连接时两个方向都能传。

- [ ] **拖文件到对方电脑**：键鼠共享时，拖着文件推过屏幕边缘，在另一台松手放下。
  - 做好的标准：放到桌面或某个文件夹，文件出现在那里；拖回来或按 Esc 能取消；收不了文件的地方给出提示；两个方向都可以。
  - [x] [独立小样和可行性报告](plans/drag-files-prototype.md)已完成。产品接入和交互验证待做。

- [ ] **（规划中）配对后直接在两台设备间备份与恢复**：把现有的备份与恢复接到「我的设备」上。
  - 做好的标准：配对后，一台能直接用另一台的配置还原自己，不用手动拷备份文件；还原前看得到会改什么；私钥和密码默认不传。

- [ ] **（规划中）Android 应用（Flutter）**：和 Windows 端配对，共享剪贴板、互传文件；桌面宠物能否上手机。
  - 调研已做（2026-12-29，报告在本机 `artifacts/android-research.md`，不进仓库），下一步待定：先做通信小样。

- [ ] **鼠标、键盘的原生宏按键映射**：通用版（系统看得见的键），加 MX Master 3 的手势键和滚轮切换键。方案已定，未开发：见 [plans/2026-12-29-macro-keys.md](plans/2026-12-29-macro-keys.md)。

- [x] **忽略本机清单 `catalog/lock.json`**：已加入 `.gitignore`。

- [x] **解除配对的通知可能丢**（v2.0.0 起就有）。已在 v2.1.0 修好：对方当时离线或刚重连，下次连过来时会得知已被解除，并从列表里去掉。
  - [ ] 剩下的一种情况：解除之后，本机的程序在对方回来之前重启过，就不再记得解除过谁，对方仍会一直显示“离线”。补救：在对方那台上也解除一次。

- [x] **官网更新到 v2.1.0**（官网项目是 `owo-service-page`）。2026-12-29 已上线：三部新视频左右滑动切换，v1.8.0 的旧视频在下面。
  - 换上新版介绍视频，中英文各一个：成品在 本机的 `artifacts\宣传视频`（不进仓库），见那里的 `目录.md`。
  - **旧视频保留**（`public/video/deployer-zh.mp4`、`deployer-en.mp4`），写明是 v2.1.0 之前版本的介绍。产品页现在每个产品只能放一个视频，要先改成能放新旧两个。
  - 截图和功能说明一起换成 v2.1.0 的。
  - 做好的标准：中英文页面都先看到新视频，旧视频还能播放，并写着是哪个版本之前的。

- [ ] **几条偶发失败的测试**（发 v2.1.0 时在 GitHub 上第一次没过，之后本机也见过两条）。
  - `LinkTests.TypingStopSendsOneFinalEndOnTheSamePairing`：GitHub 上配对约两秒后失败，与拨号上限吻合，实际原因待查。本机沙箱在 Windows 导入配对证书时已失败，未到达配对阶段。
  - `MyDevicesTests.TypedAddressLearnsThePeerOnlyAfterPairingAndReconnects`：2026-12-29 本机跑全部测试时偶尔失败，单独连跑 5 次通过，原因待查。
  - `DeviceFilesTests.StreamsTwoHundredMegabytesWhileBeatsClipboardAndPetsKeepMoving`：2026-12-29 本机跑全部测试时偶尔有一次节拍超过 50 毫秒，单独连跑 3 次通过。
  - [x] `FtpStrictTlsTests.PlainFtpIsNotAffected`：占满测试夹具原先会随机选用的整个被动端口段后复现了 `425 Failed to enter passive mode`。改成让操作系统直接分配监听端口，原测试已通过。GitHub 那次的具体端口占用情况未确认。

- [ ] **v1.8.1 → v2.x 开发计划**（82 项，已按 P0–P4 统一排序；v1.8.1 到 v1.11.0 的条目已写完并通过测试，合成 v1.11.0 于 2026-12-27 发布；#76–#82 在 v1.12.0；#21–#25、#83 和宠物的家在 v2.0.0；进度见 [接力报告](plans/2026-12-26-handoff.md)）：见 [plans/2026-12-26-roadmap.md](plans/2026-12-26-roadmap.md)。进度在那份文件里勾选。

- [x] **宠物小窝：每只宠物有自己的家**。已做完，随 v2.0.0 发布：见 [plans/2026-12-28-pet-homes.md](plans/2026-12-28-pet-homes.md)。
  - 宠物已经在桌面上时，「宠物小窝」的选择器不再重复画它，换成适合它的家，例如鹦鹉用装饰好的大鸟笼。
  - 第一次使用、还没让宠物出场时，所有的家都是空的。
  - 装饰品随陪伴时间慢慢增加，来源有生物习性、性格、出门遇到的随机事件、宠物之间的交流。
  - 做好的标准：每只内置宠物都有自己的家和装饰；已得到的装饰不会丢，两台电脑一致；浅色、深色和两套界面风格都好看。

## 🥇 第一档：补全已经开了头的能力（顺手、闭环）

- [x] **智能体会话备份（Option A：只采小而关键的部分）** ✅
  - 实现：给 `EnvCaptureSource` 加 `IncludeDirs`（命名子目录递归采集，遵守脱敏与敏感名排除），接到 Claude（`projects\*\memory`、`memory`、`commands`、`agents`）与 Codex（`memory`）源。
  - 大体积 transcripts（`projects\<p>\*.jsonl`）/缓存/`auth.json` 因只采 `memory` 子目录而天然排除；复用既有 capture/restore 管线，恢复已递归遍历。

- [x] **配置漂移 / Diff 视图** ✅
  - 实现：`EnvCapture.PreviewApply` 干跑，逐文件标记 New/Changed/Same（按大小+字节比对）。「环境配置恢复」前列出将新增/覆盖的文件与计数；configs/ 为空或已一致时直接短路提示。
  - 注：当前覆盖恢复（restore）方向。capture 方向（windows-terminal 反复覆盖）建议用「杂项」里的彻底取消跟踪解决。

- [x] **「把当前勾选保存为 Profile」** ✅
  - 实现：安装中心「存为方案」按钮 → 输入名称 → 写 `catalog/profiles/<name>.json`（已存在则确认覆盖）→ 加入「方案」下拉。`CatalogLoader.SaveProfile`/`ProfileExists` 落在 Core。

## 🥈 第二档：可靠性 / 可观测

- [x] **部署报告（Deployment Report）** ✅
  - 实现：`DeployReport.ToHtml`（逐项 状态/耗时/信息 + 成功/失败/跳过 汇总，沿用 inventory 样式）。apply 实际执行后写入 `%APPDATA% 应用目录/reports/deploy-<stamp>.html` 并弹窗询问是否打开。

- [x] **SHA256 回填工具** ✅
  - 实现：CLI `owowindeployer hash [--all] [--only ids] [--write]` —— 下载便携项安装包算 SHA256，`--write` 用「定位 url 字符串就地插入」方式回写 catalog.json（保留注释/格式）。默认只读打印。

- [x] **自动化测试基线** ✅
  - 实现：`src/OwOWinDeployer.Core.Tests`（xUnit，net10.0），当时 47 个测试（现在数量更多，以 `dotnet test` 为准）覆盖 `Selection.Resolve`、`CatalogLoader`、`Secrets.Redact`/`IsTextConfig`、i18n 三语键对齐+占位符、`CatalogValidator`。`dotnet test` 全绿。
  - 注：`EnvCapture.Glob()` 为 private，未直接测；改测公开纯逻辑。

## 🥉 第三档：进阶 / 锦上添花

- [x] **还原点（Restore Point）** ✅ — `RestorePoint.CreateAsync`（`Checkpoint-Computer`）+ 设置页「批量安装前创建系统还原点」开关；安装前创建，失败（需管理员且启用系统还原）时询问是否仍继续。
- [x] **定时导出** ✅ — App 新增无界面入口 `--capture <repoRoot>`（跑导出管线，仅非敏感，置于单实例守卫之前，GUI 开着也能跑）+ `ScheduledExport`（schtasks）每日/每周/登录时任务；采集页加「定时采集」开关+频率。
- [x] **远程 apply** ✅ — `RemoteDeploy`（内置 ssh.exe/scp.exe，仅密钥认证、无密码）+ 自包含对话框：测试连通 → 推送仓库到目标机 → 运行部署命令（默认 `owowindeployer apply --silent`）并显示输出；入口在配置同步页的卡片。

## 杂项 / 已知待办

- [ ] **彻底取消跟踪 `configs/windows-terminal/settings.json`**（像 vscode 那样改为不入库），否则采集会反复覆盖该模板。
- [x] **更新界面截图** ✅ — `assets/images/{zh,en}/`，中英文 README 各用对应语言的界面，均为演示数据。
- [ ] **仓库改名后的旧地址**：`bootstrap.ps1`、应用内链接仍写 `Tommy131/owo-win-deployer`，目前靠 GitHub 跳转生效。
