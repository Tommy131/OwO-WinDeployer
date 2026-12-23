namespace OwOWinDeployer.Core.Net;

/// <summary>
/// One machine's hosts file as this app manages it. The Windows file
/// (<c>%SystemRoot%\System32\drivers\etc\hosts</c>) holds the mappings: groups and the on/off switch
/// of each mapping are written into a marked block as comments, so a text editor can still read the file. Notes are
/// not written there, see <see cref="HostsEntry.Note"/>.
///
/// Lines outside the block (<see cref="Prefix"/>, <see cref="Suffix"/>) are the system's own
/// lines and are written back unchanged. Lines inside the block that this app does not understand
/// (<see cref="ForeignLines"/>) are kept and written back too, so a hand edit is never dropped.
/// </summary>
public sealed class HostsDocument
{
    public const int SchemaVersion = 1;

    /// <summary>Text before the managed block, joined with LF, no trailing newline. Empty when the file starts with the block.</summary>
    public string Prefix { get; set; } = "";

    /// <summary>Text after the managed block, joined with LF, no trailing newline.</summary>
    public string Suffix { get; set; } = "";

    /// <summary>True when the file already contained this app's block. False means the mappings were read from a plain hosts file and have not been written back yet.</summary>
    public bool Managed { get; set; }

    /// <summary>The block was written by an earlier version, with notes behind the mappings or names that are not ASCII.
    /// Writing it once puts that right.</summary>
    public bool Outdated { get; set; }

    public List<HostsGroup> Groups { get; } = new();

    /// <summary>Unrecognised lines found inside the managed block, kept verbatim so a hand edit survives a rewrite.</summary>
    public List<string> ForeignLines { get; } = new();

    public IEnumerable<HostsEntry> Entries => Groups.SelectMany(g => g.Entries);
}

/// <summary>A named, ordered set of mappings. Order is the order lines are written, which is the order Windows matches them.</summary>
public sealed class HostsGroup
{
    /// <summary>Stable id, written into the file so a renamed group keeps its entries. 32 hex chars.</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = "";

    /// <summary>A disabled group is written entirely as comments, so none of its mappings take effect. Re-enabling restores each entry's own switch.</summary>
    public bool Enabled { get; set; } = true;

    public List<HostsEntry> Entries { get; } = new();
}

/// <summary>One address-to-hostname mapping. One hostname per entry, so each can carry its own note and switch.</summary>
public sealed class HostsEntry
{
    /// <summary>In-memory identity. Not written to the file; a reload assigns new ids.</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Address { get; set; } = "";
    public string Host { get; set; } = "";

    /// <summary>Free text shown next to the mapping. The app keeps it in its own data; it never reaches the hosts file.</summary>
    public string Note { get; set; } = "";

    /// <summary>A disabled entry is written as a comment, so it stays in the file without taking effect.</summary>
    public bool Enabled { get; set; } = true;
}
