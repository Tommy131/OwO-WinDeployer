using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using OwOWinDeployer.Core.Engine;

namespace OwOWinDeployer.App.Services.Fleet;

/// <summary>Every message the two sides understand. The set is closed: anything else ends the connection.
/// Nothing here carries a command, an argument or a download address — a controller can only name catalog ids
/// and, optionally, versions and an install root that the managed computer checks itself.</summary>
public enum FleetKind
{
    Hello,          // managed → controller, first message
    Welcome,        // controller → managed: we already trust each other
    PairStart,      // controller → managed: one pairing attempt (J-PAKE round 1)
    PairReply,      // managed → controller: rounds 1 and 2
    PairRound2,     // controller → managed
    PairConfirm,    // managed → controller: proof of the shared secret
    PairDone,       // controller → managed: accepted or not, plus the controller's proof
    Inventory, InventoryResult,
    Plan, PlanResult,
    Run, Progress, ItemState, RunState,
    Status, Cancel, Unpair, Error,
}

public enum FleetItemStatus { Pending, ToInstall, Installed, Installing, Ok, Skipped, Failed, Blocked }

public sealed class FleetItem
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public FleetItemStatus Status { get; set; }
    public string? Message { get; set; }
    /// <summary>The folder that was asked for. A winget package may ignore it and use its own default.</summary>
    public string? Location { get; set; }
    /// <summary>The version that was asked for; null for the newest.</summary>
    public string? Version { get; set; }
}

public sealed class FleetMessage
{
    public FleetKind Kind { get; set; }

    // Hello
    public string? DeviceName { get; set; }
    public string? AppVersion { get; set; }
    public string? Os { get; set; }
    public bool Trusted { get; set; }
    public bool PairingOpen { get; set; }
    public bool WingetAvailable { get; set; }
    public long FreeBytes { get; set; }
    /// <summary>Understands <see cref="Versions"/>. An older agent would ignore them and install the newest.</summary>
    public bool TakesVersions { get; set; }

    // pairing
    public ClipRound1? Round1 { get; set; }
    public ClipRound2? Round2 { get; set; }
    public byte[]? Tag { get; set; }
    public bool Ok { get; set; }

    // work
    public List<string>? Ids { get; set; }
    /// <summary>Catalog id → version, for items that should not get the newest one.</summary>
    public Dictionary<string, string>? Versions { get; set; }
    public string? InstallRoot { get; set; }
    public bool AdminOnly { get; set; } = true;
    public string? RunId { get; set; }
    public bool Running { get; set; }
    /// <summary>How long the run took, by the managed computer's own clock; 0 while it runs.</summary>
    public long Seconds { get; set; }
    public List<FleetItem>? Items { get; set; }
    public List<InstalledProgram>? Programs { get; set; }
    public string? Text { get; set; }
}

public static class FleetWire
{
    public const int Proto = 1;
    public const string Magic = "OwOWinDeployer-fleet-1";
    public const int DefaultPort = 47820;
    public const int DiscoveryPort = 47821;

    /// <summary>Cap after pairing (an inventory of a few thousand programs fits easily).</summary>
    public const int MaxMessage = 4 * 1024 * 1024;
    /// <summary>Cap before the peer is trusted.</summary>
    public const int MaxUntrusted = 16 * 1024;

    private static readonly JsonSerializerOptions Options = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
    };

    public static byte[] Serialize(FleetMessage m) => JsonSerializer.SerializeToUtf8Bytes(m, Options);

    public static FleetMessage Parse(byte[] bytes)
    {
        try
        {
            var m = JsonSerializer.Deserialize<FleetMessage>(bytes, Options);
            if (m != null && Enum.IsDefined(m.Kind)) return m;
        }
        catch (JsonException) { }
        throw new IOException("unknown or malformed message");
    }
}
