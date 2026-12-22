# Command line

The single-file package ships `owowindeployer-cli.exe` and the short alias `owodeploy.exe`; the other two packages have them under `cli/`. Run these from the extracted folder.

```powershell
.\owodeploy.exe plan --profile dev
```

```powershell
.\owodeploy.exe apply --profile dev --silent --log deploy.log
```

## Commands

| Command | What it does |
|---|---|
| `list` | List the catalog |
| `plan` | Show what would be installed and what already is (no changes) |
| `apply` | Install |
| `apply-config` | Apply configs |
| `export` | Capture local configs into the repository |
| `ssh-setup [--register]` | Generate this machine's SSH key, optionally register it on GitHub |
| `sync` | `git pull`, apply configs and show the install plan |
| `save [--message m] [--push]` | Commit config changes |
| `doctor` | Health check (duplicate or broken PATH entries, `*_HOME` variables) |
| `validate` | Validate the catalog; exit code 1 on errors |
| `lock` | Write installed versions to `catalog/lock.json` |
| `export-dsc [--out f]` | YAML for `winget configure` |
| `inventory [--format csv\|json\|html] [--out f]` | Export installed software |
| `download-only [--out d]` | Download installers only (offline deployment) |
| `migrate --export d \| --import d` | Export or restore a migration kit |
| `hash [--all] [--write]` | SHA-256 of portable packages |

## Options

| Option | What it does |
|---|---|
| `--profile <name>` | `dev` / `full` / `ai-station` or your own |
| `--only <id,…>` / `--category <name>` / `--all` | What to work on |
| `--yes` / `--silent` | No prompts; `--silent` also turns colour off |
| `--locked` | Install the versions in `lock.json` |
| `--log <file>` / `--catalog <path>` | Log to a file / use another catalog |
| `--lang zh\|en\|de` | Output language (or the `WINDEPLOY_LANG` variable) |
