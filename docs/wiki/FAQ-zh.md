# 常见问题与从源码构建

**SmartScreen 或杀软拦截？** 程序没有代码签名。选“更多信息 → 仍要运行”，或改用 `with-runtime` 包；被隔离时在“病毒和威胁防护 → 保护历史记录”里恢复。

**winget 安装全部失败？** 先确认 `winget --version` 可用。没有就从 [aka.ms/getwinget](https://aka.ms/getwinget) 安装“应用安装程序”。

**提示找不到清单？** 要运行解压出来的整个目录里的程序；单独下载的 `OwOWinDeployer.exe` 旁边没有 `catalog/`。

**软件显示可更新但更新失败？** 安装器类型和 winget 记录不一致时无法覆盖，请在软件内更新。

**想换成清透界面，或换回经典？** 在“设置 → 外观 → 界面风格”里点一下即可，功能、数据和设置都不变。

**看不到某个页面？** 在“设置 → 常规 → 使用场景”里调高级别，或按 `Ctrl+K` 搜索。

**终端页面不能用？** 需要 Windows 10 1809 及以上。

**为什么会问我点 star？** 用了一两天后问一次，之后隔几天再问。填 GitHub 用户名检查一下，查到点过就不再出现；用户名只发给 GitHub，并记在本机。资料设为私密的话查不到。

**出错了去哪看？** 数据目录里的 `logs/app.log` 和 `crash.log`。仍解决不了请[提 Issue](https://github.com/Tommy131/OwO-WinDeployer/issues)（不接受未经邀请的 Pull Request）。提交前请删掉日志里的个人信息。

## 从源码构建

需要 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)。

```powershell
dotnet build OwOWinDeployer.sln
```

```powershell
dotnet test OwOWinDeployer.sln
```

```powershell
dotnet run --project src/OwOWinDeployer.App
```

打包用 `scripts/build.ps1`。ZIP 里的数据目录（`catalog/`、`configs/`、`assets/icons/`、`tools/`）只包含 git 跟踪的文件。

设计与约定见 [DESIGN.md](https://github.com/Tommy131/OwO-WinDeployer/blob/main/docs/DESIGN.md)，版本变化见 [CHANGELOG](https://github.com/Tommy131/OwO-WinDeployer/blob/main/docs/CHANGELOG.md)。
