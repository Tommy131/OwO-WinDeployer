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
| System Overview | Processor, graphics, memory, disks, battery, activation; click any line for the details; drive health (SMART) including USB; safe eject; software inventory export |
| Maintenance | SFC, DISM, chkdsk, network reset, icon cache rebuild, event log digest. SFC, DISM and chkdsk can check first; each repair explains its consequences and reports the error code when it fails |
| Processes / Startup items | Process tree by application with total CPU and memory, search and sorting; ending a system process warns first, and a failure says why; enable or disable startup entries. Removing one can be undone and files go to the Recycle Bin; when unsure, disable it instead |
| Power / Environment variables | Switch power plans; edit user and system variables. Changes are listed before saving and the last save can be undone; PATH is edited line by line; values that look like secrets are hidden |
| System Tweaks | Reversible registry switches (extensions, hidden files, dark mode, classic context menu …) |
| Hosts | Grouped mappings with backups; asks for elevation only when writing |

Actions that need administrator rights raise their own UAC prompt.
