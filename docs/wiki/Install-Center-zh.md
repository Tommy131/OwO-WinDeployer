# 软件安装中心

清单里有 357 个软件，分 15 类。

## 装软件

1. 勾选要装的软件，或点“快速勾选”套用一个方案。
2. 按“开始安装”，在“运行进度”页看下载速度、剩余时间和每一项的结果。

已经装好的软件会被跳过，可以放心重复执行。右键单个软件可安装、卸载、启动、更新或查看日志。右侧的图标可在**平铺**和**列表**两种显示方式间切换。

列表上方的三个菜单：

- **快速勾选**：全选、反选、恢复上次勾选、套用方案、把勾选存为方案、为勾选的软件设置安装路径。
- **筛选**：只看已安装或未安装的，或只看某几个分组。筛选生效时按钮会变色并写明条件，点“重置”恢复。筛选不影响已勾选的软件。
- **更新**：更新全部有新版本的软件，或只更新勾选的；也可以隐藏“可更新”标记。

| 预设 | 内容 |
|---|---|
| `dev` | 精简开发机：核心工具链、系统依赖、VS Code、Windows Terminal |
| `full` | 功能完整的主力机 |
| `ai-station` | `dev` 加本地和云端 AI 工具 |

“快速勾选 → 把勾选存为方案”可以把当前勾选存成自己的预设。

## 安装方式

大多数软件走 winget。其余方式：便携包（下载、校验、解压并加入 PATH）、git 克隆、安装程序、GitHub 发行版、conda 环境、VS Code 扩展。标着“手动”的软件会打开下载页，由你自己安装。

## 一键部署 OwO! Host

清单里的 `owo-host` 会下载 [OwO! Host](https://github.com/OwOTeam/OwO-Host) 的最新发行版，核对 SHA-256，然后运行它自带的安装命令。再次执行时只在有新版本时更新。没装 VMware 时会跳过与 VMware 相关的参数。

注意：首次安装只验证 SHA-256（能发现下载损坏或单个文件被替换），不验证发行签名。

## 添加自己的软件

编辑 `catalog/catalog.json`，不用改代码：

```jsonc
{
  "id": "nodejs",
  "name": "Node.js 24",
  "category": "dev",
  "default": false,
  "install": { "method": "winget", "id": "OpenJS.NodeJS" },
  "detect": { "cmd": "node" }
}
```

英文和德文简介写在 `catalog/i18n/{en,de}.json`。改完运行 `owowindeployer validate` 检查。字段说明见[设计文档 §6](https://github.com/Tommy131/OwO-WinDeployer/blob/main/docs/DESIGN.md)。
