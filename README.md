# <img src="assets/branding/app-icon.svg" alt="" width="40" align="center"> OwO! Win Deployer

**English** · [简体中文](README_CH.md)

**A new PC that still feels like yours.**

OwO! Win Deployer sets up a Windows PC from scratch: tick the programs you want and press once, then bring your settings along in one package. Keep the old PC, too. Both can share one keyboard and mouse, the clipboard and a desktop pet.

![Install Center: programs are ticked, and the button at the top right says how many will be installed](assets/images/en/install-center.webp)

The **Community edition** is free for personal study and research, see [Author and license](#author-and-license). **Current version: v2.1.0**, for 64-bit Windows 10 (1809) or later, in English, Chinese and German.

[Install](#install) · [Get started in five minutes](#get-started-in-five-minutes) · [User guide](https://github.com/Tommy131/OwO-WinDeployer/wiki) · [Software list](https://github.com/Tommy131/OwO-WinDeployer/wiki/Software-List) · [Demo video](https://service.owoserver.com/products/deployer)

## What makes it different

### Set up a new PC in one go

- **358 programs, just tick them.** From browsers to whole toolchains. What is installed already is skipped, and what fails can be tried again.
- **Your settings come along.** Pack the settings of your editors, terminal and Git, and restore them on the new PC. You see what will change first, and can undo it afterwards.
- **Many PCs at once.** Plan the installation of several PCs on your network from one of them.

![Backup & Restore: choosing the settings to take along](assets/images/en/backup.webp)

### Two PCs that work as one

- **One keyboard and mouse.** Push the pointer past the edge of the screen and it is on the other PC.
- **Copy here, paste there.** Text, pictures and files. A transfer goes on after the connection drops.
- **Type six digits once,** and they connect by themselves from then on. Everything stays on your local network, encrypted, and each part has its own switch.

![My devices: two PCs are connected, with the screens arranged as on the desk](assets/images/en/my-devices.webp)

### A desktop pet that keeps you company

An owl, budgies, a hamster and a cat follow your typing and dance to your music. Each has a home and keeps a diary. When you move to the other PC, your pet flies, digs or climbs over by itself.

![Pet House: the budgie and its big cage](assets/images/en/pet-house.webp)

### And more

| Feature | What it does |
| --- | --- |
| [Disk cleanup](https://github.com/Tommy131/OwO-WinDeployer/wiki/System-Maintenance) | Scan, tick, confirm, and only then delete. Finds build output such as `node_modules` and `target`, too |
| [Terminal](https://github.com/Tommy131/OwO-WinDeployer/wiki/Developer-Tools) | Tabs for PowerShell, cmd, WSL and ssh |
| [FTP and SFTP](https://github.com/Tommy131/OwO-WinDeployer/wiki/Developer-Tools) | Two panes, transfers that resume, and a server of your own |
| [System maintenance](https://github.com/Tommy131/OwO-WinDeployer/wiki/System-Maintenance) | Overview, disk health, processes, startup items, environment variables and repairs |
| [AI quotas](https://github.com/Tommy131/OwO-WinDeployer/wiki/Developer-Tools) | What is left of Claude Code, Codex and others. The pet tells you before it runs out |
| [Command line](https://github.com/Tommy131/OwO-WinDeployer/wiki/CLI) | See the plan before you apply it, also unattended |

For everything else, see [Features in detail](https://github.com/Tommy131/OwO-WinDeployer/wiki/Features).

<details>
<summary>More screenshots</summary>

| Progress | Terminal |
| :---: | :---: |
| ![Progress](assets/images/en/progress.webp) | ![Terminal](assets/images/en/terminal.webp) |
| **FTP transfer** | **SFTP / FTP connections** |
| ![FTP transfer](assets/images/en/ftp.webp) | ![SFTP / FTP connections](assets/images/en/sftp.webp) |
| **Network tools** | **Disk cleanup** |
| ![Network tools](assets/images/en/network-tools.webp) | ![Disk cleanup](assets/images/en/disk-cleanup.webp) |
| **Typing test and desktop pet** | |
| ![Typing test and desktop pet](assets/images/en/desktop-pet.webp) | |

</details>

The pictures show the Clear look with made-up data. Classic is the default; switch under "Settings → Appearance".

## Install

Download a ZIP from the [releases page](https://github.com/Tommy131/OwO-WinDeployer/releases/latest), extract it and run `OwOWinDeployer.exe`:

| The file name contains | Good for |
| --- | --- |
| `singlefile` | **Recommended.** Needs no .NET |
| `with-runtime` | Needs no .NET, and antivirus programs raise fewer false alarms |
| `framework` | The smallest. Install the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) first |

On a brand-new PC, one command in PowerShell downloads and opens it:

```powershell
irm https://raw.githubusercontent.com/Tommy131/OwO-WinDeployer/main/bootstrap/bootstrap.ps1 | iex
```

Windows warns about an unknown publisher the first time, because the program does not have a paid signature yet. Choose "More info → Run anyway". If your antivirus blocks it, see [what to do](https://github.com/Tommy131/OwO-WinDeployer/wiki/Requirements-and-Safety).

## Get started in five minutes

1. **Choose how you will use it.** Everyday use, system maintenance or development. This only decides which pages you see, and you can change it at any time.
2. **Install programs.** Tick them in the Install Center and press the button at the top right.
3. **Take your settings along.** Choose them under "Backup & Restore" on the old PC, save the package, and restore it on the new one.
4. **Connect another PC.** Open "My devices" on both. One shows six digits, you type them on the other.
5. **Find anything.** Press `Ctrl+K` to search pages, programs and settings.

The [user guide](https://github.com/Tommy131/OwO-WinDeployer/wiki/Getting-Started) explains each step.

## More documentation

| Looking for | Go to |
| --- | --- |
| How to use it, step by step | [User guide](https://github.com/Tommy131/OwO-WinDeployer/wiki), [frequently asked questions](https://github.com/Tommy131/OwO-WinDeployer/wiki/FAQ) |
| What every page can do | [Features in detail](https://github.com/Tommy131/OwO-WinDeployer/wiki/Features) |
| Which programs there are, and how to add your own | [Software list](https://github.com/Tommy131/OwO-WinDeployer/wiki/Software-List) |
| Requirements, safety, known limits | [Requirements, safety and limits](https://github.com/Tommy131/OwO-WinDeployer/wiki/Requirements-and-Safety) |
| Making your own pet | [Desktop pets](https://github.com/Tommy131/OwO-WinDeployer/wiki/Desktop-Pet) |
| Building from source, and the libraries used | [Architecture and building from source](https://github.com/Tommy131/OwO-WinDeployer/wiki/Building) |
| Contributing (in Chinese) | [Design](docs/DESIGN.md), [change log](docs/CHANGELOG.md), [development rules](CLAUDE.md) |

## Author and license

Developed by HanskiJay ([Tommy131](https://github.com/Tommy131)). Found a problem? Please [open an issue](https://github.com/Tommy131/OwO-WinDeployer/issues). Unsolicited pull requests are not accepted. If you like the program, give it a star.

The **Community edition** is released under [CC BY-NC-SA 4.0](LICENSE), Copyright © 2026 HanskiJay. You may use, change and share it for personal study, research and non-commercial projects, on these conditions:

- **Give credit.** Keep the copyright notices and say whether you changed anything.
- **No commercial use.** Not in commercial products or services, or for profit. For a commercial license, write to hanskijay@owoblog.com or see the [services page](https://service.owoserver.com).
- **Share alike.** A changed version must be published under the same license, not as closed source.

The author is the sole copyright holder, is not bound by the non-commercial condition, and keeps all rights, including commercial use and other licenses. The open-source libraries used keep their own licenses, see [third-party dependencies](https://github.com/Tommy131/OwO-WinDeployer/wiki/Building).
