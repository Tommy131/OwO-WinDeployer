namespace OwOWinDeployer.Core.Backup;

/// <summary><c>manifest.json</c> inside a backup archive. Paths are tokenized (see <see cref="PathTokens"/>).</summary>
public sealed class BackupManifest
{
    public const int CurrentSchema = 1;
    /// <summary>Version of the app's own data inside a backup. A newer one is not restored.</summary>
    public const int CurrentAppFormat = 1;

    public int Schema { get; set; } = CurrentSchema;
    public string Machine { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public bool IncludesSecrets { get; set; }
    public int AppFormat { get; set; }
    public List<BackupFile> Files { get; set; } = new();
    public List<BackupLink> Links { get; set; } = new();
    public List<ExtensionList> Extensions { get; set; } = new();

    /// <summary>The user's own picks travel with the backup, so a new machine backs them up again.</summary>
    public List<CustomEntry> Custom { get; set; } = new();

    /// <summary>Catalog ids of the software installed when the backup was made.</summary>
    public List<string> Software { get; set; } = new();
}

public sealed class BackupFile
{
    /// <summary>Name of the archive entry holding the content.</summary>
    public string Entry { get; set; } = "";
    public string Path { get; set; } = "";
    /// <summary>A recipe id, or <c>custom:&lt;id&gt;</c>.</summary>
    public string Source { get; set; } = "";
    public long Size { get; set; }
    public bool Redacted { get; set; }
    /// <summary>When the file had last been changed (UTC). Not in backups of earlier versions.</summary>
    public DateTime? Modified { get; set; }
    /// <summary>Set when the entry holds only these top-level keys of the JSON file at <see cref="Path"/>.</summary>
    public List<string>? Keys { get; set; }
}

public sealed class BackupLink
{
    public string Path { get; set; } = "";
    public string Target { get; set; } = "";
    public string Source { get; set; } = "";
}

public sealed class ExtensionList
{
    public string Source { get; set; } = "";
    public List<string> Ids { get; set; } = new();
}

/// <summary>A file or folder the user added by hand.</summary>
public sealed class CustomEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public bool IsFolder { get; set; }
    public List<string> Exclude { get; set; } = new() { "node_modules", ".git", "*.tmp" };
}
