# Getting started

## Requirements

Windows 10 1809 (17763) or later, x64. Installing software needs winget ("App Installer"); older systems can get it from [aka.ms/getwinget](https://aka.ms/getwinget).

## Download

Get one ZIP from the [releases page](https://github.com/Tommy131/OwO-WinDeployer/releases/latest), extract it and run `OwOWinDeployer.exe`.

| Package | For |
|---|---|
| `singlefile` (≈ 139 MB) | **Recommended**: one executable, no .NET needed |
| `with-runtime` (≈ 115 MB) | Multi-file, no .NET needed, fewer antivirus false positives |
| `framework` (≈ 13 MB) | You already have the [.NET 10 desktop runtime](https://dotnet.microsoft.com/download/dotnet/10.0) |

On a brand-new machine one line also works (clones the repository, downloads the app and starts it):

```powershell
irm https://raw.githubusercontent.com/Tommy131/OwO-WinDeployer/main/bootstrap/bootstrap.ps1 | iex
```

The app is not code-signed. If SmartScreen appears, choose "More info → Run anyway".

## First launch

The app asks what you will use it for and gives a short tour that points at the buttons to use. Change it any time under Settings → General → Usage; the tour can be repeated there.

| Level | Pages added | Software categories added |
|---|---|---|
| Everyday use (default) | Install Center, Backup & Restore, Progress, System Overview, Quick Launch, Pet House, Typing Test, AI Quotas, Logs, About, Settings | System dependencies, office, media, games |
| System maintenance | Power, Maintenance, Disk Cleanup, Processes, Startup items, Environment variables, System Tweaks, My devices, Clipboard Sync, SSH and remote deploy, Hosts, Network and string tools | Utilities, hardware monitoring, browsers |
| Development & operations | Terminal, Remote Desktop, Service Config, FTP, Batch deploy, Cloudflare DDNS, WSL, Advanced Tools | Everything else |

A level only controls what is shown, not what your account may do. Pages above your level can still be found with `Ctrl+K`. The search also knows everyday words such as “edit video”, “disk full” or “send files”.

## Picture and nickname

The top of the sidebar shows your picture and nickname, with the Windows user and the name of the computer below. Click it to choose a picture or a nickname; without a picture, the first letter of the name stands in. Both stay on this computer unless **Picture and nickname** is on at both PCs in [My Devices](My-Devices).

## Looks

There are two looks with the same functions: Classic (default, close to the Settings of Windows 11) and Clear (glass sidebar, rounder corners, pill buttons). Switch under Settings → Appearance → Look, or press `Ctrl+K` and search for the look; it applies at once. Both have light and dark themes.

## Where data lives

Settings, logs and reports are kept in `data/` next to the program, or in `%LOCALAPPDATA%\OwOWinDeployer` when that folder is read-only. Keep `data/` when you upgrade.

Next: [Install Center](Install-Center)

## Touch screens
Swipe to scroll. Press and hold instead of a right click; a button without a menu shows its description. Once you use a mouse again, the interface returns to normal.
