# System maintenance and disk cleanup

These pages appear from the "System maintenance" level (System Overview is always shown).

## Disk cleanup

The flow is **scan → tick → confirm → delete**. Deletion bypasses the Recycle Bin, and nothing is cleaned in the background or on a schedule.

- **Caches and leftovers**: Windows temp and update caches, Recycle Bin, browser and editor caches, npm / pip / NuGet / Gradle / Cargo / Go caches, Claude Code / Codex / Gemini CLI logs and history, model and automation-browser caches.
- **Build output and agent worktrees**: scan a folder or a whole drive for `node_modules`, `.venv`, `bin/obj`, `target`, `dist` and the git worktrees coding agents leave behind.

Only caches that rebuild themselves are ticked by default. Anything that must be downloaded again, and personal data (history, Recycle Bin, local Maven repository, Windows.old), is yours to tick.

Never removed: files tracked by git, worktrees with uncommitted changes or commits found nowhere else, whatever a junction points to, and system or user root folders.

## Other tools

| Page | What it does |
|---|---|
| System Overview | CPU, memory, disks, battery, activation; drive SMART including USB; safe eject; software inventory export |
| Maintenance | SFC, DISM, chkdsk, network reset, icon cache rebuild, event log digest |
| Processes / Startup items | Process tree by application; enable or disable startup entries |
| Power / Environment variables | Switch power plans; edit user and system variables |
| System Tweaks | Reversible registry switches (extensions, hidden files, dark mode, classic context menu …) |
| Hosts | Grouped mappings with backups; asks for elevation only when writing |

Actions that need administrator rights raise their own UAC prompt.
