namespace OwOWinDeployer.App.Services.Net;

/// <summary>Non-secret connection settings for one Ubuntu GNOME Remote Desktop endpoint.</summary>
public sealed class GnomeRemoteProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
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

    public GnomeRemoteProfile Clone() => new()
    {
        Id = Id,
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
}
