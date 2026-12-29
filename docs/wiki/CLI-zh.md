# 命令行

单文件包里是 `owowindeployer-cli.exe` 和简短别名 `owodeploy.exe`；另外两种包在 `cli/` 目录下。下面的命令在解压目录里执行。

```powershell
.\owodeploy.exe plan --profile dev
```

```powershell
.\owodeploy.exe apply --profile dev --silent --log deploy.log
```

## 命令

| 命令 | 作用 |
|---|---|
| `list` | 列出清单里的软件 |
| `plan` | 显示会装什么、哪些已装（不执行） |
| `apply` | 执行安装 |
| `apply-config` | 套用配置 |
| `export` | 把本机配置采集回仓库 |
| `ssh-setup [--register]` | 生成本机 SSH 密钥，可登记到 GitHub |
| `sync` | `git pull`、套用配置并显示安装计划 |
| `save [--message m] [--push]` | 提交配置改动 |
| `doctor` | 环境体检（PATH 重复或失效、`*_HOME` 变量） |
| `validate` | 校验清单，有错误时退出码为 1 |
| `lock` | 把已装版本写入 `catalog/lock.json` |
| `export-dsc [--out f]` | 导出 `winget configure` 用的 YAML |
| `inventory [--format csv\|json\|html] [--out f]` | 导出本机软件清单 |
| `download-only [--out d]` | 只下载安装包（离线部署） |
| `migrate --export d \| --import d` | 迁移包导出和还原 |
| `hash [--all] [--write]` | 计算便携包的 SHA-256，`--write` 写回清单 |

## 选项

| 选项 | 作用 |
|---|---|
| `--profile <名称>` | `dev` / `full` / `ai-station` 或自定义方案 |
| `--only <id,…>` / `--category <类别>` / `--all` | 选择范围 |
| `--yes` / `--silent` | 不询问；`--silent` 同时关闭彩色输出 |
| `--locked` | 按 `lock.json` 的版本安装 |
| `--log <文件>` / `--catalog <路径>` | 写日志 / 指定清单 |
| `--lang zh\|en\|de` | 输出语言（也可用环境变量 `WINDEPLOY_LANG`） |
