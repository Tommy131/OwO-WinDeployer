# Install Center

The catalog holds 358 programs in 15 categories.

## Installing

1. Tick what you want, or apply a preset from the "⋯" menu.
2. Press the button at the top right, which says how many programs it installs and updates, and follow speed, time left and per-item results on the Progress page.

What you tick and untick is remembered, also after a restart, and the programs are listed before anything starts. While installing you can "Skip this one" or cancel everything; "Retry" repeats a failed operation as it was.

Installed programs are skipped, so running again is safe. Right-click a program to install, uninstall, launch, update or view its log. The icons on the right switch between **tiles** and **list**. Click the heading of a category to fold it; what is ticked inside is still installed, and the heading says how many.

Above the list:

- **Filter**: show only installed or not installed programs, or only some groups; click the name of a group to go straight to it. While a filter is on, the button is coloured and says what it filters; "Reset" shows everything again. It does not change what is ticked.
- **Update**: update everything that has a new version, or only the selected programs; you can also hide the "Update" badges. Only shown while there is something to update.
- **⋯**: select all, select none, invert, restore the previous selection, apply a profile, save the selection as a profile, set an install path for the selected programs, and fold or unfold all categories.

| Preset | Contents |
|---|---|
| `dev` | Lean developer machine: core toolchain, system pieces, VS Code, Windows Terminal |
| `full` | A full primary machine |
| `ai-station` | `dev` plus local and cloud AI tools |

"⋯ → Save selection as profile" keeps the current selection as your own preset.

## Install methods

Most programs use winget. The others: portable packages (download, verify, extract, add to PATH), git clone, installers, GitHub releases, conda environments and VS Code extensions. "Manual" items open the download page for you.

## One-click OwO! Host deploy

The `owo-host` item downloads the latest [OwO! Host](https://github.com/OwOTeam/OwO-Host) release, checks its SHA-256 and runs its own setup command. Running it again only updates when there is a newer version. VMware-related arguments are skipped when VMware is not installed.

Note: a first install checks SHA-256 only (it catches a damaged download or one swapped file), not the release signature.

## Uninstalling

- **Uninstall only** removes the program and keeps your configuration. Enter cancels, so nothing is removed by accident.
- **Uninstall and delete the configuration** lists what goes; it ends up in the Recycle Bin. The button is missing when there is no configuration that can be deleted on its own.

Only files that belong to the program are removed. A program in a shared folder without an install record is refused; open the folder and handle it yourself. Leftovers found afterwards have to be ticked one by one, and nothing is deleted by default.

> In v1.8.0 and earlier, deleting the configuration as well could remove unrelated files. Please update to v1.11.0.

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
