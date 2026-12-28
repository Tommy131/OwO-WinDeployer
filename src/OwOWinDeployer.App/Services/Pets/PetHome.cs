using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OwOWinDeployer.App.Services.Pets;

/// <summary>Who can look after the pet, and the number of the last handoff.</summary>
public sealed record PetHome
{
    internal const string FileName = "pet-home.json";
    public string Owner { get; }
    public long Number { get; }
    public string? Partner { get; init; }
    public string? PartnerName { get; init; }
    public Guid Ticket { get; init; }
    public bool Recovered { get; init; }
    public bool CopyMissing { get; init; }
    public bool MergeApplied { get; init; }
    public long CopyRevision { get; init; }
    public string? InstalledCopyHash { get; init; }

    public PetHome(string owner) : this(owner, 0) { }

    [JsonConstructor]
    public PetHome(string owner, long number)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        if (owner.Length > 128 || owner.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
            throw new ArgumentException("Invalid pet owner.", nameof(owner));
        ArgumentOutOfRangeException.ThrowIfNegative(number);
        (Owner, Number) = (owner, number);
    }

    public bool IsOwnedBy(string device) => StringComparer.Ordinal.Equals(Owner, device);

    /// <summary>Propose a handoff. The caller adopts it after the other device has saved the bundle.</summary>
    public PetHome TransferTo(string device) => IsOwnedBy(device) ? this : new(device, checked(Number + 1));

    /// <summary>Both devices make the same choice if two takeovers used the same number.</summary>
    public bool Supersedes(PetHome current) => Number > current.Number
        || Number == current.Number && StringComparer.Ordinal.Compare(Owner, current.Owner) > 0;

    public static PetHome? Load(string root)
    {
        try
        {
            using var stream = File.OpenRead(Path.Combine(root, FileName));
            if (stream.Length > 2048) throw new InvalidDataException("Invalid pet home.");
            var home = JsonSerializer.Deserialize<PetHome>(stream, PetCare.BundleJson);
            if (home == null || home.CopyRevision < 0 || home.InstalledCopyHash is { } hash && (hash.Length != 64 || !hash.All(Uri.IsHexDigit)))
                throw new InvalidDataException("Invalid pet home.");
            return home;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    public void Save(string root) => PetBundleStorage.WriteHome(root, JsonSerializer.SerializeToUtf8Bytes(this));
}
