# Architecture and building from source

For those who want to read the code or build it.

## Architecture

```
OwO-WinDeployer/
├── src/
│   ├── OwOWinDeployer.Core/          # Pure library: install engine, config sync, disk cleanup, i18n, models
│   │   ├── Catalog/             # Manifest loading, validation, path variables
│   │   ├── Engine/              # Orchestration, detection, install methods, update and uninstall
│   │   ├── Config/              # Config apply / capture / redaction
│   │   ├── DiskClean/           # Cache list, project build output scan, safe delete
│   │   ├── Export/              # DSC export
│   │   ├── I18n/                # Localizer (embedded zh/en/de JSON)
│   │   └── Models/ · Net/ · Util/
│   ├── OwOWinDeployer.Cli/           # Command-line entry point (thin wrapper)
│   ├── OwOWinDeployer.App/           # WPF GUI
│   │   ├── Views/ · ViewModels/ # Grouped by feature (folder = sub-namespace)
│   │   ├── Services/            # System integration (Sys · Net · Software · Terminal · Ftp · Infra …)
│   │   └── Behaviors/
│   ├── OwOWinDeployer.Core.Tests/    # xUnit tests
│   └── OwOWinDeployer.App.Tests/
├── catalog/
│   ├── catalog.json             # Software manifest (358 items)
│   ├── i18n/{en,de}.json        # Translated summaries
│   ├── profiles/                # Presets (dev · full · ai-station)
│   └── hosts.example.json       # Hostname → preset template
├── configs/                     # Dotfile store (personal data is git-ignored)
├── assets/                      # Icons and screenshots
├── pets/                        # Community pets (index.json)
├── tools/                       # Bundled smartctl
├── bootstrap/bootstrap.ps1      # Bare-metal bootstrap
├── scripts/                     # build.ps1 · check-i18n.ps1 · check-version-sync.ps1 · preview.ps1
├── docs/                        # DESIGN.md (authoritative) · CHANGELOG.md · wiki/
├── .github/workflows/release.yml
└── OwOWinDeployer.sln
```

### Layer Summary

| Layer | Project | Notes |
|---|---|---|
| Engine | `OwOWinDeployer.Core` | Pure .NET 10 library; no registry/WMI dependency (usable in CLI and GUI) |
| CLI | `OwOWinDeployer.Cli` | Thin wrapper exposing 16 commands; suitable for scripts and CI |
| GUI | `OwOWinDeployer.App` | WPF MVVM; system integration (WMI · ConPTY · P/Invoke) isolated to this layer |

### Key Design Principles

- **Data / engine separation**: `catalog.json` is pure data; adding software requires no engine changes
- **Idempotent installs**: detect-then-install; safe to re-run
- **Path variables**: `${DevRoot}` / `${ToolsDir}` set once on first run, work across machines
- **Security-first**: SSH private keys generated per device, never committed; exports auto-redact secrets
- **Usage levels**: registry, WSL and other advanced pages are not shown until you choose a level that includes them


## Build and develop

```powershell
# Build the full solution
dotnet build OwOWinDeployer.sln

# Run the GUI
dotnet run --project src/OwOWinDeployer.App

# Run the CLI
dotnet run --project src/OwOWinDeployer.Cli -- list
dotnet run --project src/OwOWinDeployer.Cli -- plan  --profile dev
dotnet run --project src/OwOWinDeployer.Cli -- apply --profile dev --yes
```

### Build release packages (locally, same variants as the release CI)

```powershell
powershell -ExecutionPolicy Bypass -File scripts/build.ps1
# Prompts which variant(s) to build (default: framework only). Each becomes one ZIP under build/
# (GUI + CLI + catalog/configs/assets/tools); intermediate folders are removed after zipping:
#   OwO-Win-Deployer-v<ver>-win-x64-framework.zip     (framework-dependent, smallest — needs .NET 10 desktop runtime)
#   OwO-Win-Deployer-v<ver>-win-x64-singlefile.zip    (self-contained single OwOWinDeployer.exe)
#   OwO-Win-Deployer-v<ver>-win-x64-with-runtime.zip  (self-contained, multi-file — no .NET needed on target)
# The singlefile variant also leaves build/OwOWinDeployer.exe, runnable as-is.

# Skip the prompt with -Variant (framework | singlefile | with-runtime | all):
powershell -ExecutionPolicy Bypass -File scripts/build.ps1 -Variant all
powershell -ExecutionPolicy Bypass -File scripts/build.ps1 -Variant singlefile -Run   # build, then launch
```

Pushing a `v*` tag triggers `.github/workflows/release.yml`, which builds the three ZIP variants and the GUI executable and attaches them to a GitHub Release.


## Third-party dependencies

This app is built on the following open-source libraries — many thanks to their authors. Each is used under its own license.

| Library | Version | Purpose | License |
|---|---|---|---|
| [.NET 10 · WPF](https://dotnet.microsoft.com/) | 10.0 | The app framework and UI the whole application runs on | MIT |
| [NAudio](https://github.com/naudio/NAudio) | 2.2.1 | Audio capture and signal processing for the desktop waveform widget and pet beat detection | MIT |
| [AvalonEdit](https://github.com/icsharpcode/AvalonEdit) | 6.3.0.90 | Code editor with line numbers and syntax highlighting (service-config editor) | MIT |
| [SSH.NET](https://github.com/sshnet/SSH.NET) | 2026.0.1 | SSH protocol behind the SFTP client (cryptography from BouncyCastle, MIT) | MIT |
| [BouncyCastle.Cryptography](https://github.com/bcgit/bc-csharp) | 2.7.0 | J-PAKE for My Devices and fleet deployment pairing. Also used by SSH.NET | MIT |
| [LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) | 0.9.4 | Hardware sensors (CPU/GPU power, temperature, load) for the system overview / temperature monitor | MPL-2.0 / MIT |
| [System.Speech](https://www.nuget.org/packages/System.Speech) | 9.0.0 | System text-to-speech for the hardware temperature voice alerts | MIT |
| [Microsoft PowerToys](https://github.com/microsoft/PowerToys) | Optional | Can be installed from the Install Center | MIT |
| [smartmontools](https://www.smartmontools.org/) (`tools/smartctl.exe`) | 7.5 | Bundled stand-alone program that reads drive SMART data | GPL-2.0 |
