# Config sync and multiple machines

Configs live in `configs/`, independent of what is installed: a machine without a program still carries its settings and can apply them later.

## Capture (old machine)

The Export page writes local settings back to `configs/`: VS Code, Git, environment variables, Windows Terminal, PowerShell, npm, conda, pip and more. Tokens, passwords and API keys are redacted by default; the keywords can be changed in Settings. Capture can be scheduled.

## Apply (new machine)

Apply configs or restore the environment on the Config Sync page. Restoring first lists the files that will be added or overwritten; overwritten files are backed up as `.bak.<timestamp>`.

## SSH keys

Each machine generates its own ed25519 key; private keys never enter the repository. Optionally register the public key on GitHub with `gh`.

## Several machines

| Way | What it does |
|---|---|
| `save --push` / `sync` | One machine commits configs, another pulls and applies |
| `catalog/hosts.json` | Picks a preset by hostname (see `hosts.example.json`) |
| `lock` + `apply --locked` | Installs the same set of versions |
| `migrate --export / --import` | Migration kit for a new machine |
| Remote deploy | Pushes the repository over SSH and runs a deploy there |

## Keep personal data out of public repositories

`configs/ssh`, `configs/codex`, `configs/claude`, `configs/gnupg`, the git identity and editor settings are git-ignored by default. To version your own configs, use a **private** repository and check `git status` before pushing.
