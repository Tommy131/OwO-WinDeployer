using OwOWinDeployer.App.Services.Net;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public sealed class GnomeRemoteDesktopTests
{
    [Fact]
    public void BuildRdpFile_UsesGnomeCompatibilityAndNeverContainsPassword()
    {
        var profile = new GnomeRemoteProfile
        {
            Name = "Office Ubuntu",
            Host = "ubuntu.example.test",
            Port = 3389,
            UserName = "alice",
            PasswordSaved = true,
        };

        var rdp = GnomeRemoteDesktop.BuildRdpFile(profile);

        Assert.Contains("full address:s:ubuntu.example.test:3389", rdp);
        Assert.Contains("username:s:alice", rdp);
        Assert.Contains("use redirection server name:i:1", rdp);
        Assert.Contains("enablecredsspsupport:i:1", rdp);
        Assert.Contains("negotiate security layer:i:1", rdp);
        Assert.DoesNotContain("enablecredsspsupport:i:0", rdp);
        Assert.DoesNotContain("negotiate security layer:i:0", rdp);
        Assert.Contains("prompt for credentials on client:i:0", rdp);
        Assert.DoesNotContain("password", rdp, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildRdpFile_UsesNlaForCurrentGnomeRemoteDesktop()
    {
        var profile = new GnomeRemoteProfile { Name = "Ubuntu", Host = "ubuntu", UserName = "alice" };

        var rdp = GnomeRemoteDesktop.BuildRdpFile(profile);

        Assert.Contains("authentication level:i:2", rdp);
        Assert.Contains("enablecredsspsupport:i:1", rdp);
        Assert.Contains("negotiate security layer:i:1", rdp);
    }

    [Fact]
    public void BuildRdpFile_EnablesGnomeSystemRemoteLoginHandover()
    {
        var profile = new GnomeRemoteProfile { Name = "Ubuntu", Host = "ubuntu", UserName = "alice" };

        var rdp = GnomeRemoteDesktop.BuildRdpFile(profile);

        Assert.Contains("use redirection server name:i:1", rdp);
    }

    [Fact]
    public void BuildRdpFile_RequestsCredentialsWhenNoSavedCredentialExists()
    {
        var profile = new GnomeRemoteProfile
        {
            Name = "Office Ubuntu",
            Host = "ubuntu.example.test",
            UserName = "alice",
            PasswordSaved = false,
        };

        var rdp = GnomeRemoteDesktop.BuildRdpFile(profile);

        Assert.Contains("prompt for credentials on client:i:1", rdp);
    }

    [Fact]
    public void BuildRdpFile_FormatsIpv6Endpoint()
    {
        var profile = new GnomeRemoteProfile { Name = "Local", Host = "[::1]", UserName = "alice" };

        var rdp = GnomeRemoteDesktop.BuildRdpFile(profile);

        Assert.Contains("full address:s:[::1]:3389", rdp);
    }

    [Theory]
    [InlineData("")]
    [InlineData("ubuntu host")]
    [InlineData("ubuntu/host")]
    [InlineData("ubuntu:3389")]
    public void Validate_RejectsInvalidHost(string host)
    {
        var profile = new GnomeRemoteProfile { Name = "Ubuntu", Host = host, UserName = "alice" };

        Assert.Equal("host", GnomeRemoteDesktop.Validate(profile));
    }

    [Fact]
    public void BuildRdpFile_OmitsDeviceRedirectionUntilTheUserSelectsSomething()
    {
        var profile = new GnomeRemoteProfile { Name = "Ubuntu", Host = "ubuntu", UserName = "alice" };

        var rdp = GnomeRemoteDesktop.BuildRdpFile(profile);

        Assert.DoesNotContain("drivestoredirect:", rdp);
        Assert.DoesNotContain("usbdevicestoredirect:", rdp);
    }

    [Fact]
    public void BuildRdpFile_WritesSelectedDrivesAndLaterDrives()
    {
        var profile = new GnomeRemoteProfile
        {
            Name = "Ubuntu",
            Host = "ubuntu",
            UserName = "alice",
            SharedDrives = ["e:", "C:\\", "C:", "bad", ""],
            ShareDynamicDrives = true,
        };

        var rdp = GnomeRemoteDesktop.BuildRdpFile(profile);

        Assert.Contains("drivestoredirect:s:C:;E:;DynamicDrives", rdp);
    }

    [Fact]
    public void BuildRdpFile_WritesDynamicDrivesAlone()
    {
        var profile = new GnomeRemoteProfile
        {
            Name = "Ubuntu",
            Host = "ubuntu",
            UserName = "alice",
            ShareDynamicDrives = true,
        };

        var rdp = GnomeRemoteDesktop.BuildRdpFile(profile);

        Assert.Contains("drivestoredirect:s:DynamicDrives", rdp);
    }

    [Fact]
    public void BuildRdpFile_WritesUsbInstanceIdsAndDropsUnsafeValues()
    {
        var profile = new GnomeRemoteProfile
        {
            Name = "Ubuntu",
            Host = "ubuntu",
            UserName = "alice",
            SharedUsbDevices =
            [
                @"USB\VID_046D&PID_C52B\5&2A0B2C3D&0&1",
                @"USB\VID_1050&PID_0407&MI_00\6&11111111&0&0000",
                @"USB\VID_046D&PID_C52B\5&2A0B2C3D&0&1",
                "not-a-device",
                @"USB\VID_1234&PID_ABCD\has;semicolon",
            ],
        };

        var rdp = GnomeRemoteDesktop.BuildRdpFile(profile);

        Assert.Contains(@"usbdevicestoredirect:s:USB\VID_046D&PID_C52B\5&2A0B2C3D&0&1;USB\VID_1050&PID_0407&MI_00\6&11111111&0&0000", rdp);
        Assert.DoesNotContain("not-a-device", rdp);
        Assert.DoesNotContain("semicolon", rdp);
        Assert.DoesNotContain("password", rdp, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildFreeRdpResourceArguments_MapsDrivesAndUsb()
    {
        var profile = new GnomeRemoteProfile
        {
            Name = "Ubuntu",
            Host = "ubuntu",
            UserName = "alice",
            SharedDrives = ["D:"],
            SharedUsbDevices = [@"USB\VID_046D&PID_C52B\5&1&0"],
        };

        var args = GnomeRemoteDesktop.BuildFreeRdpResourceArguments(profile);

        Assert.Contains("/drive:D,D:\\", args);
        Assert.Contains("/usb:id:046d:c52b", args);
    }

    [Fact]
    public void ListedLocalResources_RoundTripIntoTheRdpFile()
    {
        var snapshot = LocalResourceCatalog.Capture();
        var profile = new GnomeRemoteProfile
        {
            Name = "Ubuntu",
            Host = "ubuntu",
            UserName = "alice",
            SharedDrives = snapshot.Drives.Select(d => d.Letter).ToList(),
            SharedUsbDevices = snapshot.UsbDevices.Select(d => d.InstanceId).ToList(),
        };

        var rdp = GnomeRemoteDesktop.BuildRdpFile(profile);

        foreach (var drive in snapshot.Drives)
            Assert.Contains(drive.Letter, rdp);
        foreach (var device in snapshot.UsbDevices)
        {
            Assert.Contains(device.InstanceId, rdp);
            Assert.False(string.IsNullOrWhiteSpace(device.Name));
            Assert.Contains(device.Kind, new[] { "storage", "hid", "other" });
        }
    }

    /// <summary>Connections saved before there were types must keep producing exactly this file.</summary>
    [Fact]
    public void BuildRdpFile_GnomeFileIsByteForByteUnchanged()
    {
        var profile = new GnomeRemoteProfile
        {
            Name = "Ubuntu", Host = "ubuntu", Port = 3390, UserName = "alice", PasswordSaved = true, FullScreen = false,
            DesktopWidth = 1600, DesktopHeight = 900, SharedDrives = ["D:"], ShareDynamicDrives = true,
            SharedUsbDevices = [@"USB\VID_046D&PID_C52B\5&1&0"],
        };
        string[] lines =
        [
            "screen mode id:i:1", "use multimon:i:0", "desktopwidth:i:1600", "desktopheight:i:900", "session bpp:i:32",
            "full address:s:ubuntu:3390", "username:s:alice", "compression:i:1", "redirectclipboard:i:1", "redirectprinters:i:0",
            "drivestoredirect:s:D:;DynamicDrives", @"usbdevicestoredirect:s:USB\VID_046D&PID_C52B\5&1&0", "audiomode:i:0",
            "use redirection server name:i:1", "authentication level:i:2", "enablecredsspsupport:i:1",
            "negotiate security layer:i:1", "prompt for credentials on client:i:0", "gatewayusagemethod:i:4",
        ];

        Assert.Equal(string.Join("\r\n", lines) + "\r\n", GnomeRemoteDesktop.BuildRdpFile(profile));
    }

    [Fact]
    public void Validate_RequiresUsableProfileFields()
    {
        Assert.Equal("name", GnomeRemoteDesktop.Validate(new GnomeRemoteProfile { Host = "ubuntu", UserName = "alice" }));
        Assert.Equal("user", GnomeRemoteDesktop.Validate(new GnomeRemoteProfile { Name = "Ubuntu", Host = "ubuntu" }));
        Assert.Equal("port", GnomeRemoteDesktop.Validate(new GnomeRemoteProfile { Name = "Ubuntu", Host = "ubuntu", UserName = "alice", Port = 0 }));
    }
}
