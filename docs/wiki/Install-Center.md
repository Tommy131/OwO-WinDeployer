# Install Center

The catalog holds 357 programs in 15 categories.

## Installing

1. Tick what you want, or pick a preset under "Choose profile".
2. Press "Install" and follow speed, time left and per-item results on the Progress page.

Installed programs are skipped, so running again is safe. Right-click a program to install, uninstall, launch, update or view its log. Switch between **tiles** and **list** at the top.

| Preset | Contents |
|---|---|
| `dev` | Lean developer machine: core toolchain, system pieces, VS Code, Windows Terminal |
| `full` | A full primary machine |
| `ai-station` | `dev` plus local and cloud AI tools |

"Save as profile" keeps the current selection as your own preset.

## Install methods

Most programs use winget. The others: portable packages (download, verify, extract, add to PATH), git clone, installers, GitHub releases, conda environments and VS Code extensions. "Manual" items open the download page for you.

## One-click OwO! Host deploy

The `owo-host` item downloads the latest [OwO! Host](https://github.com/OwOTeam/OwO-Host) release, checks its SHA-256 and runs its own setup command. Running it again only updates when there is a newer version. VMware-related arguments are skipped when VMware is not installed.

Note: a first install checks SHA-256 only (it catches a damaged download or one swapped file), not the release signature.

## Adding software

Edit `catalog/catalog.json`; no code changes are needed:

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

English and German summaries go in `catalog/i18n/{en,de}.json`. Run `owowindeployer validate` afterwards. Field reference: [design document §6](https://github.com/Tommy131/OwO-WinDeployer/blob/main/docs/DESIGN.md) (Chinese).
