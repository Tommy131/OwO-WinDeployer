using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OwOWinDeployer.App.Services.Link;

internal sealed class LinkIdentity(X509Certificate2 certificate) : IDisposable
{
    public X509Certificate2 Certificate { get; } = certificate;
    public string Fingerprint { get; } = FingerprintOf(certificate);

    public static string FingerprintOf(X509Certificate cert)
        => Convert.ToHexString(SHA256.HashData(cert.GetRawCertData()));

    public static bool ValidFingerprint(string? value)
        => value is { Length: 64 } && value.All(c => c is >= '0' and <= '9' or >= 'A' and <= 'F');

    public static LinkIdentity Open(string directory)
    {
        var path = Path.Combine(directory, "devices.dat");
        var purpose = "OwO Win Deployer devices"u8.ToArray();
        try { return Load(ProtectedData.Unprotect(File.ReadAllBytes(path), purpose, DataProtectionScope.CurrentUser)); }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
        catch (CryptographicException) { }

        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=OwO Win Deployer devices", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            [new Oid("1.3.6.1.5.5.7.3.1"), new Oid("1.3.6.1.5.5.7.3.2")], false));
        using var made = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(20));
        var pfx = made.Export(X509ContentType.Pfx);
        try
        {
            LinkState.Write(path, ProtectedData.Protect(pfx, purpose, DataProtectionScope.CurrentUser));
            return new(X509CertificateLoader.LoadPkcs12(pfx, null));
        }
        finally { CryptographicOperations.ZeroMemory(pfx); }
    }

    private static LinkIdentity Load(byte[] pfx)
    {
        try
        {
            // Schannel needs a key it can open in the user's store.
            var cert = X509CertificateLoader.LoadPkcs12(pfx, null);
            if (cert.HasPrivateKey) return new(cert);
            cert.Dispose();
            throw new CryptographicException("Missing device key");
        }
        finally { CryptographicOperations.ZeroMemory(pfx); }
    }

    public void Dispose() => Certificate.Dispose();
}

internal sealed record LinkTrust(string Fingerprint, string Name, int Allowed)
{
    public int Allowed { get; set; } = Allowed;
    [JsonIgnore] public Guid PairingInstance { get; init; } = Guid.NewGuid();
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool TypingConsent { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool TypingPaused { get; set; }
    public Guid ClipboardOffer { get; set; }
    public Guid ClipboardRemoteOffer { get; set; }
    public Guid ClipboardGrant { get; set; }
}

internal static class LinkState
{
    private sealed record State(string Owner, LinkTrust[] Peers);
    private static readonly JsonSerializerOptions Strict = new()
    {
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static Dictionary<string, LinkTrust> Load(string path, string self)
    {
        try
        {
            using var file = File.OpenRead(path);
            if (file.Length > 16 * 1024) return new();
            var state = JsonSerializer.Deserialize<State>(file, Strict);
            if (state is not { Peers: { } peers } || state.Owner != self || peers.Length >= LinkEdition.MaxDevices) return new();
            var trusted = new Dictionary<string, LinkTrust>(StringComparer.Ordinal);
            foreach (var peer in peers)
            {
                if (peer == null || peer.Fingerprint == self || !LinkIdentity.ValidFingerprint(peer.Fingerprint)
                    || peer.Name != CleanName(peer.Name) || (peer.Allowed & ~LinkFeatures.All) != 0
                    || peer.ClipboardGrant != Guid.Empty && (peer.ClipboardOffer == Guid.Empty
                        || peer.ClipboardRemoteOffer == Guid.Empty || (peer.Allowed & LinkFeatures.Bit("clipboard")) == 0)
                    || !peer.TypingConsent && (peer.Allowed & LinkFeatures.Bit(Typing.TypingMessage.Feature)) != 0
                    || !trusted.TryAdd(peer.Fingerprint, peer)) return new();
            }
            var profile = LinkFeatures.Bit(ProfileSync.Feature);
            foreach (var fingerprint in LoadProfilePeers(path, self))
                if (trusted.TryGetValue(fingerprint, out var peer)) trusted[fingerprint] = peer with { Allowed = peer.Allowed | profile };
            return trusted;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    public static void Save(string path, string self, IEnumerable<LinkTrust> peers)
    {
        // 2.1.0 forgets the whole pairing when it meets a switch it does not know, so newer ones are kept beside the file.
        var all = peers.ToArray();
        var profile = LinkFeatures.Bit(ProfileSync.Feature);
        Write(ProfilePath(path), JsonSerializer.SerializeToUtf8Bytes(
            new ProfilePeers(self, all.Where(p => (p.Allowed & profile) != 0).Select(p => p.Fingerprint).ToArray())));
        Write(path, JsonSerializer.SerializeToUtf8Bytes(
            new State(self, all.Select(p => p with { Allowed = p.Allowed & LinkFeatures.InTrustFile }).ToArray())));
    }

    private sealed record ProfilePeers(string Owner, string[] Peers);

    private static string ProfilePath(string path) => Path.ChangeExtension(path, ".profile.json");

    private static string[] LoadProfilePeers(string path, string self)
    {
        try
        {
            using var file = File.OpenRead(ProfilePath(path));
            if (file.Length > 4 * 1024) return [];
            var saved = JsonSerializer.Deserialize<ProfilePeers>(file);
            return saved?.Owner == self ? saved.Peers ?? [] : [];
        }
        // Without this file the switch is just off; the pairing stays.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    public static string CleanName(string? name)
        => new((name ?? "").Where(c => !char.IsControl(c)).Take(64).ToArray());

    public static void Write(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var file = File.Create(path + ".tmp"))
        {
            file.Write(bytes);
            file.Flush(flushToDisk: true);
        }
        File.Move(path + ".tmp", path, overwrite: true);
    }
}

internal static class LinkFeatures
{
    internal const string ClipboardFiles = "clipboard-files";
    public static readonly string[] Names = ["clipboard", "pets", "music", Files.DeviceFiles.Feature, Input.InputShare.Feature, Typing.TypingMessage.Feature, ClipboardFiles, ProfileSync.Feature];
    public static int All => ((1 << Names.Length) - 1) & ~Bit(ClipboardFiles); // clipboard-files is negotiated at runtime.
    /// <summary>The switches 2.1.0 knows; only these go into devices.json.</summary>
    public const int InTrustFile = 0x3f;
    public static int Bit(string feature)
    {
        var index = Array.IndexOf(Names, feature);
        return index < 0 ? 0 : 1 << index;
    }

    public static string[] List(int mask) => Names.Where(feature => (Bit(feature) & mask) != 0).ToArray();
}
