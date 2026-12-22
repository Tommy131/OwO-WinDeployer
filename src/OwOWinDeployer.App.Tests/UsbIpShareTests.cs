using OwOWinDeployer.App.Services.Net;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public sealed class UsbIpShareTests
{
    private const string Sample = """
        Connected:
        BUSID  VID:PID    DEVICE                                                        STATE
        2-2    1050:0407  Yubico YubiKey OTP+FIDO+CCID                                  Not shared
        2-10   8087:0026  Intel(R) Wireless Bluetooth(R)                               Shared
        1-4    046d:c52b  USB Input Device                                              Attached

        Persisted:
        GUID                                  DEVICE
        11111111-2222-3333-4444-555555555555  Yubico YubiKey OTP+FIDO+CCID
        """;

    [Fact]
    public void ParseList_ReadsConnectedDevicesAndIgnoresPersistedGuids()
    {
        var devices = UsbIpShare.ParseList(Sample);

        Assert.Equal(3, devices.Count);
        Assert.Equal("2-2", devices[0].BusId);
        Assert.Equal("1050:0407", devices[0].VidPid);
        Assert.Equal("Yubico YubiKey OTP+FIDO+CCID", devices[0].Name);
        Assert.Equal("Not shared", devices[0].State);
        Assert.Equal("Shared", devices[1].State);
        Assert.Equal("Attached", devices[2].State);
        Assert.Equal("gnomerdp.usbip.state.idle", UsbIpShare.StateKey(devices[0].State));
        Assert.DoesNotContain(devices, d => d.BusId.Contains("11111111", StringComparison.Ordinal));
    }

    [Fact]
    public void BuildLinuxCommands_FillsHostAndBusId()
    {
        var commands = UsbIpShare.BuildLinuxCommands("10.0.0.8", "2-2");

        Assert.Contains("sudo apt-get install -y linux-tools-generic linux-tools-$(uname -r) hwdata", commands);
        Assert.Contains("sudo modprobe usbip-core vhci-hcd", commands);
        Assert.Contains("usbip list --remote=10.0.0.8", commands);
        Assert.Contains("sudo usbip attach --remote=10.0.0.8 --busid=2-2", commands);
        Assert.Contains("sudo usbip detach --port=0", commands);
    }

    [Fact]
    public void BuildLinuxCommands_RejectsValuesThatWouldBreakTheShell()
    {
        var commands = UsbIpShare.BuildLinuxCommands("10.0.0.8; rm -rf /", "2-2 && reboot");

        Assert.Contains("--remote=<Windows-IP>", commands);
        Assert.Contains("--busid=<BUSID>", commands);
        Assert.DoesNotContain("rm -rf", commands);
        Assert.DoesNotContain("reboot", commands);
    }
}
