using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace OwOWinDeployer.App.Services.Fleet;

/// <summary>This computer's long-term key: a self-signed certificate, stored DPAPI-protected. The other side
/// pins its fingerprint at pairing; there is no certificate authority.</summary>
public sealed class FleetIdentity : IDisposable
{
    public X509Certificate2 Certificate { get; }
    public string Fingerprint { get; }

    private FleetIdentity(X509Certificate2 certificate)
    {
        Certificate = certificate;
        Fingerprint = FingerprintOf(certificate);
    }

    public static string FingerprintOf(X509Certificate certificate)
        => Convert.ToHexString(SHA256.HashData(certificate.GetRawCertData()));

    public static FleetIdentity LoadOrCreate(string file)
    {
        if (File.Exists(file))
            try { return Load(ProtectedData.Unprotect(File.ReadAllBytes(file), null, DataProtectionScope.CurrentUser)); }
            catch (CryptographicException) { /* copied from another account or damaged: start over */ }

        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=OwO Win Deployer fleet", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            [new Oid("1.3.6.1.5.5.7.3.1"), new Oid("1.3.6.1.5.5.7.3.2")], false));
        using var made = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(20));
        var pfx = made.Export(X509ContentType.Pfx);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, ProtectedData.Protect(pfx, null, DataProtectionScope.CurrentUser));
        return Load(pfx);
    }

    // Windows' TLS stack can't use an in-memory (ephemeral) key, so the key is loaded into the user's store
    // and removed again when the certificate is disposed.
    private static FleetIdentity Load(byte[] pfx) => new(X509CertificateLoader.LoadPkcs12(pfx, null));

    public void Dispose() => Certificate.Dispose();
}

public sealed class FleetPeer
{
    public string Fingerprint { get; set; } = "";
    public string Name { get; set; } = "";
    public DateTime PairedAt { get; set; }
}

/// <summary>Who this computer trusts, and what an agent has to remember between restarts.</summary>
public sealed class FleetState
{
    public List<FleetPeer> Peers { get; set; } = new();
    public List<string> UsedRoots { get; set; } = new();
    /// <summary>Agent only: the controller's address when it is on another subnet.</summary>
    public string? ControllerAddress { get; set; }

    public static FleetState Load(string file)
    {
        // All or nothing: with one bad value nobody is trusted, instead of everybody but the bad one.
        try { if (DataFile.ReadText(file) is { } text) return JsonSerializer.Deserialize<FleetState>(text) ?? new(); }
        catch (Exception e) when (e is JsonException or NotSupportedException) { DataFile.SetAside(file); }
        return new();
    }

    public void Save(string file)
    {
        if (!DataFile.Write(file, this)) throw new IOException(file);
    }

    public bool Trusts(string fingerprint) => Peers.Any(p => p.Fingerprint == fingerprint);
}
