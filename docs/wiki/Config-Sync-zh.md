# 配置同步与多机

配置放在 `configs/` 里，和软件装不装无关：没装某个软件的电脑也带着它的配置，装上后再套用。

## 采集（旧电脑）

在“导出”页把本机配置写回 `configs/`：VS Code、Git、环境变量、Windows Terminal、PowerShell、npm、conda、pip 等。令牌、密码和 API Key 默认脱敏，脱敏关键词可在设置里改。可以开启定时采集。

## 套用（新电脑）

在“配置同步”页套用配置或恢复环境。恢复前会列出将新增和覆盖的文件；被覆盖的文件先备份为 `.bak.时间戳`。

## SSH 密钥

每台电脑生成自己的 ed25519 密钥，私钥永不进仓库。勾选后用 `gh` 把公钥登记到 GitHub。

## 多台电脑

| 做法 | 说明 |
|---|---|
| `save --push` / `sync` | 一台提交配置，另一台拉取并套用 |
| `catalog/hosts.json` | 按主机名自动选择预设（模板见 `hosts.example.json`） |
| `lock` + `apply --locked` | 按同一组版本安装 |
| `migrate --export / --import` | 打成迁移包带到新电脑 |
| 远程部署 | 通过 SSH 把仓库推到另一台机器并执行部署 |

## 别把个人数据传上去

`configs/ssh`、`configs/codex`、`configs/claude`、`configs/gnupg`、git 身份和编辑器设置默认在 `.gitignore` 里。如果你要把自己的配置纳入版本管理，请用**私有**仓库，并在推送前检查 `git status`。
