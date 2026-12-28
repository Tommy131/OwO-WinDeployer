namespace OwOWinDeployer.Core.Models;

/// <summary>Root of catalog.json — the single source of truth for what can be installed.</summary>
public sealed class Catalog
{
    public int SchemaVersion { get; set; } = 1;
    public Dictionary<string, string> PathVars { get; set; } = new();
    public List<string> Categories { get; set; } = new();
    public List<CatalogItem> Items { get; set; } = new();
}

/// <summary>One installable software / toolchain / environment entry.</summary>
public sealed class CatalogItem
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Summary { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Featured { get; set; }

    /// <summary>Localized display names by language code (en/de), loaded from catalog/i18n/names-&lt;lang&gt;.json.
    /// zh uses <see cref="Name"/>. Not persisted to catalog.json.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public Dictionary<string, string> LocalizedName { get; } = new();

    /// <summary>Display name in the given language: the localized override if present, else <see cref="Name"/>.</summary>
    public string NameFor(string lang)
        => lang != "zh" && LocalizedName.TryGetValue(lang, out var n) && !string.IsNullOrWhiteSpace(n) ? n : Name;

    /// <summary>Localized summaries by language code (en/de), loaded from catalog/i18n/&lt;lang&gt;.json.
    /// zh is the canonical <see cref="Summary"/>. Not persisted to catalog.json.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public Dictionary<string, string> LocalizedSummary { get; } = new();

    /// <summary>Summary in the given language: the localized override if present, else the zh <see cref="Summary"/>.</summary>
    public string? SummaryFor(string lang)
        => lang != "zh" && LocalizedSummary.TryGetValue(lang, out var s) && !string.IsNullOrWhiteSpace(s) ? s : Summary;

    public string? Icon { get; set; }
    public string? Homepage { get; set; }
    public string Category { get; set; } = "";

    /// <summary>Pre-checked by default (forced tier). Optional items are false.</summary>
    public bool Default { get; set; }

    /// <summary>An everyday tool: shown at every usage level, although its category appears only at a higher one.</summary>
    public bool Everyday { get; set; }

    /// <summary>A runtime or library without a program of its own: nothing to start.</summary>
    public bool NoLaunch { get; set; }

    /// <summary>Pinned version (portable packages). Null = latest.</summary>
    public string? Version { get; set; }

    public List<string>? Depends { get; set; }

    public InstallSpec Install { get; set; } = new();
    public DetectSpec? Detect { get; set; }
    public ConfigSpec? Config { get; set; }

    /// <summary>User-chosen install path for this run (winget --location / portable extractTo / git dest). Not persisted.</summary>
    public string? InstallPathOverride { get; set; }

    /// <summary>What the last update check found winget can upgrade for this item. Not persisted.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<Engine.WingetUpgrade> PendingUpgrades { get; set; } = Array.Empty<Engine.WingetUpgrade>();

    /// <summary>Preferred executable to launch (basename, e.g. "FurMark_GUI") when the install dir holds
    /// several exes and the auto-pick would choose the wrong one (a CLI/engine instead of the GUI).</summary>
    public string? LaunchExe { get; set; }
}

/// <summary>How to install an item. Fields used depend on <see cref="Method"/>.</summary>
public sealed class InstallSpec
{
    /// <summary>winget | winget-bundle | portable | git | conda | vscode-ext | script</summary>
    public string Method { get; set; } = "";

    // winget
    public string? Id { get; set; }
    public string? Scope { get; set; }
    public string? Source { get; set; }   // e.g. "msstore" for Store-only packages

    // winget-bundle
    public List<string>? Ids { get; set; }

    // portable
    public string? Url { get; set; }
    public string? Sha256 { get; set; }
    public string? ExtractTo { get; set; }
    public int? Strip { get; set; }
    public List<string>? Path { get; set; }

    // git
    public string? Repo { get; set; }
    public string? Branch { get; set; }
    public string? Dest { get; set; }

    // exe (download an installer and run it); Args = optional silent flags
    public string? Args { get; set; }

    // local (install from a repo-bundled package if present, else fall back to manual download).
    // Repo-relative path/glob, e.g. "assets/packages/VMware-workstation-full-*.7z".
    public string? LocalPackage { get; set; }

    // conda
    public string? EnvFile { get; set; }
    public string? EnvName { get; set; }

    // vscode-ext
    public string? Extensions { get; set; }

    // script
    public string? Run { get; set; }

    // github-setup (a GitHub release archive carrying its own setup program): Repo is "owner/name", Run is
    // the program inside the archive, Args are its install arguments, detect.path is where it ends up.
    public string? Asset { get; set; }          // wildcard for the archive asset, e.g. "*-windows-x64.zip"
    public string? Sums { get; set; }           // checksum list asset, e.g. "SHA256SUMS.txt"
    public string? Requires { get; set; }       // file Args depend on; without it FallbackArgs are used
    public string? FallbackArgs { get; set; }
    public string? UpdateArgs { get; set; }
    public string? UninstallArgs { get; set; }
    public string? PurgeArgs { get; set; }      // uninstall that also deletes the program's data
}

/// <summary>Idempotency probe — how to tell an item is already installed.</summary>
public sealed class DetectSpec
{
    public string? Cmd { get; set; }
    public string? Path { get; set; }
    public string? WingetId { get; set; }

    /// <summary>Display-name prefix to match in ARP (`winget list`) — for apps winget doesn't track by id.</summary>
    public string? Arp { get; set; }

    /// <summary>Process base-name hint for running detection (e.g. MSIX/Store apps like Claude that
    /// have no classic ARP entry). Used only by process matching, not install detection.</summary>
    public string? Proc { get; set; }

    /// <summary>Env var (e.g. GOROOT / JAVA_HOME / PHP_HOME / LUA_HOME / GCC_HOME / CATALINA_HOME) whose
    /// value, if set to an existing directory, means the toolchain is already installed there. Drives both
    /// detection and the auto-set-after-install of the same variable.</summary>
    public string? EnvVar { get; set; }
}

/// <summary>Config payload that travels in the repo regardless of install state.</summary>
public sealed class ConfigSpec
{
    /// <summary>Repo dir holding the config payload (default configs/&lt;id&gt;).</summary>
    public string? Source { get; set; }

    /// <summary>Machine base dir the files live in (e.g. %APPDATA%/Code/User).</summary>
    public string? Target { get; set; }

    /// <summary>Specific files to sync (relative). Required for precise export/capture.</summary>
    public List<string>? Files { get; set; }

    /// <summary>VS Code extension list path (for the vscode-ext flow).</summary>
    public string? Extensions { get; set; }

    /// <summary>always | ifInstalled | ask</summary>
    public string ApplyWhen { get; set; } = "ifInstalled";
}

/// <summary>A named preset that selects a subset of the catalog.</summary>
public sealed class Profile
{
    public string Name { get; set; } = "";
    public string? Extends { get; set; }

    /// <summary>Tokens: an item id, "@category:&lt;cat&gt;", "@all", or "@default".</summary>
    public List<string> Select { get; set; } = new();
    public List<string> Deselect { get; set; } = new();
}
