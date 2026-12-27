using System.Text.Json;
using System.Text.Json.Serialization;

namespace OwOWinDeployer.App.Services.Net;

/// <summary>What is on the other end. A string in the file, so that a type from a newer version stays as it is.</summary>
public static class RemoteType
{
    public const string Gnome = "gnome";
    public const string Windows = "windows";
    public const string Linux = "linux";   // xrdp or KDE
    public const string Vnc = "vnc";

    public static readonly IReadOnlyList<string> All = [Gnome, Windows, Linux, Vnc];

    public static bool IsRdp(string type) => type is Gnome or Windows or Linux;
    public static int DefaultPort(string type) => type == Vnc ? 5900 : 3389;

    /// <summary>The port after the type was changed: one that the user chose stays.</summary>
    public static string FollowPort(string port, string from, string to)
        => port.Trim() == DefaultPort(from).ToString() ? DefaultPort(to).ToString() : port;
}

/// <summary>Non-secret connection settings for one remote desktop.</summary>
public sealed class GnomeRemoteProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Type { get; set; } = RemoteType.Gnome;
    public string Name { get; set; } = "";
    public string Host { get; set; } = "";
    public int Port { get; set; } = 3389;
    public string UserName { get; set; } = "";
    public bool PasswordSaved { get; set; }
    public bool FullScreen { get; set; } = true;
    public int DesktopWidth { get; set; } = 1920;
    public int DesktopHeight { get; set; } = 1080;
    /// <summary>Drive letters to share, such as <c>C:</c>. Empty shares nothing.</summary>
    public List<string> SharedDrives { get; set; } = new();
    /// <summary>Also share drives that are plugged in after the session starts (<c>DynamicDrives</c>).</summary>
    public bool ShareDynamicDrives { get; set; }
    /// <summary>USB instance ids (<c>USB\VID_xxxx&amp;PID_yyyy\…</c>) to hand to the remote session.</summary>
    public List<string> SharedUsbDevices { get; set; } = new();

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }

    public GnomeRemoteProfile Clone() => new()
    {
        Id = Id,
        Type = Type,
        Unknown = Unknown,
        Name = Name,
        Host = Host,
        Port = Port,
        UserName = UserName,
        PasswordSaved = PasswordSaved,
        FullScreen = FullScreen,
        DesktopWidth = DesktopWidth,
        DesktopHeight = DesktopHeight,
        SharedDrives = new List<string>(SharedDrives ?? []),
        ShareDynamicDrives = ShareDynamicDrives,
        SharedUsbDevices = new List<string>(SharedUsbDevices ?? []),
    };
}

public sealed class GnomeRemoteProfileConfig
{
    public int Version { get; set; } = 1;
    public List<GnomeRemoteProfile> Profiles { get; set; } = new();
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}
