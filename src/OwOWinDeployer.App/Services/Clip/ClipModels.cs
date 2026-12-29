using System.Text;
using System.Text.Json.Serialization;

namespace OwOWinDeployer.App.Services.Clip;

/// <summary>The kind of payload one clipboard entry carries (v1: text + image).</summary>
public enum ClipKind { Text, Image }

/// <summary>One shared clipboard item. Pure data — serialized to JSON for the wire and (optionally)
/// for on-disk history. UI-facing display (thumbnails, localized preview) is computed in the row VM.</summary>
public sealed class ClipEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public ClipKind Kind { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Guid ShareGrant { get; set; }
    public string? SharePeer { get; set; }

    /// <summary>Text payload (Kind == Text). Rich text is captured as its plain-text projection.</summary>
    public string? Text { get; set; }

    /// <summary>PNG-encoded bitmap (Kind == Image). System.Text.Json (de)serializes this as base64.</summary>
    public byte[]? Image { get; set; }
    public int ImageW { get; set; }
    public int ImageH { get; set; }

    /// <summary>Instance id of the device that produced this entry.</summary>
    public string OriginId { get; set; } = "";
    /// <summary>Friendly device name that produced this entry (for the board's 来源 column).</summary>
    public string OriginName { get; set; } = "";

    /// <summary>Unix-ms creation time; rendered locally in the viewer.</summary>
    public long CreatedAtUnix { get; set; }

    /// <summary>Logical board order, independent of the displayed creation time.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long OrderStamp { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long OrderSequence { get; set; }

    [JsonIgnore] public DateTime CreatedAt => DateTimeOffset.FromUnixTimeMilliseconds(CreatedAtUnix).LocalDateTime;

    /// <summary>A stable content fingerprint (Kind + payload) used to suppress echo loops when a remote
    /// entry is mirrored onto the local clipboard, and to dedupe identical consecutive copies.</summary>
    public string ContentHash()
    {
        var sb = new StringBuilder();
        sb.Append((int)Kind).Append('|');
        if (Kind == ClipKind.Text) sb.Append(Text);
        else if (Image != null) sb.Append(Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(Image)));
        return sb.ToString();
    }

    public static long NowUnix() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}

/// <summary>Persisted clipboard-sync settings (clipsync.json). Clipboard CONTENT is never stored here;
/// on-disk history (when enabled) lives in a separate file and is opt-in.</summary>
public sealed class ClipSyncConfig
{
    /// <summary>Stable per-install identity advertised in beacons and bound into the pairing exchange. Generated
    /// once (when blank) and persisted, so this device keeps the same id across restarts.</summary>
    public string InstanceId { get; set; } = "";

    /// <summary>Friendly name advertised to peers and shown as the 来源 of entries from this machine.</summary>
    public string DeviceName { get; set; } = Environment.MachineName;

    /// <summary>TCP port this device listens on for inbound pairing + the encrypted link.</summary>
    public int Port { get; set; } = 47655;

    /// <summary>UDP port for the multicast presence beacon (discovery).</summary>
    public int DiscoveryPort { get; set; } = 47654;

    /// <summary>Bind discovery to one interface IP (the real LAN NIC) instead of all of them; "" = all (auto).
    /// Use when many virtual adapters (VMware / Hyper-V / WSL / VirtualBox) make auto-discovery pick the
    /// wrong NIC. Manual connect-by-IP is unaffected by this.</summary>
    public string DiscoveryInterface { get; set; } = "";

    /// <summary>When true, an arriving remote entry is also written to the local Windows clipboard
    /// (true "sync"); when false, it only enters the shared board for preview/manual copy. Default off.</summary>
    public bool AutoApplyToLocal { get; set; } = false;

    public bool ShareFiles { get; set; }
    public bool SendFilesOnCopy { get; set; }

    /// <summary>When true, the shared board is persisted to disk and survives a restart; when false it lives
    /// only in memory (safer for sensitive clipboard content). Default off.</summary>
    public bool PersistHistory { get; set; } = false;

    /// <summary>Max entries kept in the board / on-disk history (oldest pruned beyond this).</summary>
    public int HistoryLimit { get; set; } = 100;

    /// <summary>Images larger than this (bytes, PNG-encoded) are dropped rather than shared. Default 4 MB.</summary>
    public int MaxImageBytes { get; set; } = 4 * 1024 * 1024;

    public ClipSyncConfig Clone() => (ClipSyncConfig)MemberwiseClone();
}
