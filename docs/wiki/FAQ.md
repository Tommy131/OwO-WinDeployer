# FAQ and building from source

**SmartScreen or antivirus blocks it?** The app is not code-signed. Choose "More info → Run anyway", or use the `with-runtime` package; restore a quarantined file under "Virus & threat protection → Protection history".

**Every winget install fails?** Check that `winget --version` works; otherwise install "App Installer" from [aka.ms/getwinget](https://aka.ms/getwinget).

**"Catalog not found"?** Run the program from the extracted folder; a bare downloaded `OwOWinDeployer.exe` has no `catalog/` next to it.

**An update is offered but fails?** winget cannot overwrite an install made with a different installer type. Update from inside the program.

**Want the Clear look, or Classic back?** Switch under Settings → Appearance → Look. Functions, data and settings stay the same.

**A page is missing?** Raise the level under Settings → General → Usage, or search with `Ctrl+K`.

**The terminal page is unavailable?** It needs Windows 10 1809 or later.

**Why does it ask for a star?** It asks after a day or two of use, and again every few days. Enter your GitHub user name to check: once your star is found, it stops asking. The name is sent only to GitHub and kept on this computer. Stars of private profiles cannot be seen.

**Where to look after an error?** `logs/app.log` and `crash.log` in the data folder. If that does not help, [open an issue](https://github.com/Tommy131/OwO-WinDeployer/issues) (unsolicited pull requests are not accepted). Remove personal details from logs first.

## Building from source

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
dotnet build OwOWinDeployer.sln
```

```powershell
dotnet test OwOWinDeployer.sln
```

```powershell
dotnet run --project src/OwOWinDeployer.App
```

Package with `scripts/build.ps1`. The data folders in the ZIP (`catalog/`, `configs/`, `assets/icons/`, `tools/`) contain only files tracked by git.

Design: [DESIGN.md](https://github.com/Tommy131/OwO-WinDeployer/blob/main/docs/DESIGN.md) (Chinese). Release notes: [CHANGELOG](https://github.com/Tommy131/OwO-WinDeployer/blob/main/docs/CHANGELOG.md).
