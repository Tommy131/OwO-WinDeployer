using System.IO;
using OwOWinDeployer.App.Services.Net;
using OwOWinDeployer.App.ViewModels.Tools;
using Xunit;

namespace OwOWinDeployer.App.Tests;

[Collection("Language")]
public sealed class RemoteDesktopTypeTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "owo-remote-" + Guid.NewGuid().ToString("N"));
    private string Data => Path.Combine(_folder, "gnome-remote-desktop.json");
    private readonly List<string> _credentialCalls = new();

    public RemoteDesktopTypeTests() => Directory.CreateDirectory(_folder);
    public void Dispose() => Directory.Delete(_folder, true);

    private GnomeRemoteDesktopViewModel Page(UnsavedChoice choice = UnsavedChoice.Cancel, string? viewer = null)
    {
        var credentials = new RemoteCredentials((_, _) => false, (h, p, _, _) => _credentialCalls.Add($"write {h}:{p}"),
            (h, p) => _credentialCalls.Add($"delete {h}:{p}"), (_, _, _) => { });
        return new GnomeRemoteDesktopViewModel(Data, credentials, () => viewer) { AskUnsaved = () => choice, Later = a => a() };
    }

    private static GnomeRemoteProfile Profile(string type, string host = "pc") => new()
    {
        Type = type, Name = "n", Host = host, UserName = "alice", Port = RemoteType.DefaultPort(type),
        SharedDrives = ["D:"], SharedUsbDevices = [@"USB\VID_046D&PID_C52B\5&1&0"],
    };

    [Theory]
    [InlineData(RemoteType.Windows, true)]
    [InlineData(RemoteType.Linux, false)]
    public void RdpFile_OfOtherTypes_IsTheGnomeFileWithoutWhatTheyDoNotTake(string type, bool usb)
    {
        var expected = GnomeRemoteDesktop.BuildRdpFile(Profile(RemoteType.Gnome)).Split("\r\n")
            .Where(l => l != "use redirection server name:i:1" && (usb || !l.StartsWith("usbdevicestoredirect:")));

        Assert.Equal(expected, GnomeRemoteDesktop.BuildRdpFile(Profile(type)).Split("\r\n"));
        Assert.Equal(usb, GnomeRemoteDesktop.BuildFreeRdpResourceArguments(Profile(type)).Any(a => a.StartsWith("/usb:")));
    }

    [Theory]
    [InlineData(RemoteType.Vnc)]
    [InlineData("spice")]
    public void RdpFile_IsNotBuiltForOtherProtocols(string type)
        => Assert.Throws<ArgumentException>(() => GnomeRemoteDesktop.BuildRdpFile(Profile(type)));

    [Theory]
    [InlineData("mac.local", 5900, "mac.local::5900")]
    [InlineData("10.0.0.5", 5901, "10.0.0.5::5901")]
    [InlineData("[fe80::1%4]", 5900, "[fe80::1%4]::5900")]
    public void VncViewer_GetsHostAndPortAsOneArgument(string host, int port, string argument)
    {
        var profile = Profile(RemoteType.Vnc, host);
        profile.Port = port;

        var info = VncClient.StartInfo(@"C:\x\vncviewer.exe", profile);

        Assert.Equal([argument], info.ArgumentList);
        Assert.Equal("", info.Arguments);
        Assert.False(info.UseShellExecute);
    }

    [Theory]
    [InlineData("-passwd")]
    [InlineData("-via=host")]
    [InlineData("Passwd=x")]
    [InlineData("a b")]
    [InlineData("a\"b")]
    [InlineData("..\\x.tigervnc")]
    public void Vnc_RefusesAHostThatCouldBeAnOption(string host)
    {
        Assert.Equal("host", GnomeRemoteDesktop.Validate(Profile(RemoteType.Vnc, host)));
        Assert.Throws<ArgumentException>(() => VncClient.StartInfo("v.exe", Profile(RemoteType.Vnc, host)));
    }

    [Fact]
    public void Validate_AsksEachTypeOnlyForItsFields()
    {
        var bare = new GnomeRemoteProfile { Type = RemoteType.Vnc, Name = "n", Host = "pc", DesktopWidth = 0 };
        Assert.Empty(GnomeRemoteDesktop.Errors(bare));
        bare.Type = RemoteType.Windows;
        Assert.Equal(["user", "width"], GnomeRemoteDesktop.Errors(bare));
        Assert.Equal("host", GnomeRemoteDesktop.Validate(Profile(RemoteType.Gnome, "-pc")));
    }

    [Fact]
    public void VncViewer_TigerIsFirst_AndRealVncIsNotTaken()
    {
        string[] programs = [@"C:\P", @"C:\P86"], path = [@"C:\P\RealVNC\VNC Viewer", @"C:\tools"];

        Assert.Equal(@"C:\P\TigerVNC\vncviewer.exe", VncClient.Find(programs, path, _ => true));
        Assert.Equal(@"C:\P86\TigerVNC\vncviewer.exe", VncClient.Find(programs, path, f => f != @"C:\P\TigerVNC\vncviewer.exe"));
        Assert.Equal(@"C:\tools\vncviewer.exe", VncClient.Find(programs, path, f => f.EndsWith(@"\vncviewer.exe") && !f.Contains("TigerVNC")));
        Assert.Null(VncClient.Find(programs, path, _ => false));
    }

    [Theory]
    [InlineData("3389", RemoteType.Gnome, RemoteType.Vnc, "5900")]
    [InlineData("5900", RemoteType.Vnc, RemoteType.Windows, "3389")]
    [InlineData("3390", RemoteType.Gnome, RemoteType.Vnc, "3390")]
    [InlineData("5901", RemoteType.Vnc, RemoteType.Gnome, "5901")]
    public void PortPreset_FollowsTheTypeOnlyWhileUnchanged(string port, string from, string to, string expected)
        => Assert.Equal(expected, RemoteType.FollowPort(port, from, to));

    [Fact]
    public void OldData_IsGnome_AndUnknownDataSurvivesSaving()
    {
        File.WriteAllText(Data, """
            { "Version": 2, "Folders": ["x"], "Profiles": [
              { "Id": "a", "Name": "old", "Host": "h", "Port": 3389, "UserName": "u" },
              { "Id": "b", "Type": "spice", "Name": "new", "Host": "s", "Port": 5930, "Ticket": { "n": 1 }, "PasswordSaved": true } ] }
            """);

        var page = Page();
        Assert.Equal(RemoteType.Gnome, page.Type);
        page.Name = "renamed";
        Assert.True(page.SaveCurrent());
        page.SelectedProfile = page.Profiles[1];
        page.Name = "newer";
        Assert.False(page.ConnectCommand.CanExecute(null));
        Assert.True(page.SaveCurrent());

        var config = GnomeRemoteDesktopStore.Read(Data);
        Assert.Equal(["renamed", "newer"], config.Profiles.Select(p => p.Name));
        Assert.Equal((2, "spice", 5930, true), (config.Version, config.Profiles[1].Type, config.Profiles[1].Port, config.Profiles[1].PasswordSaved));
        Assert.Equal(1, config.Profiles[1].Unknown!["Ticket"].GetProperty("n").GetInt32());
        Assert.True(config.Unknown!.ContainsKey("Folders"));
        Assert.DoesNotContain(_credentialCalls, c => c.Contains("s:5930"));
    }

    private void TwoSaved() => GnomeRemoteDesktopStore.Save(Data,
    [
        new() { Id = "a", Name = "first", Host = "one", UserName = "u" },
        new() { Id = "b", Name = "second", Host = "two", UserName = "u" },
    ]);

    [Theory]
    [InlineData(UnsavedChoice.Cancel, "edited", "first")]
    [InlineData(UnsavedChoice.Discard, "second", "first")]
    [InlineData(UnsavedChoice.Save, "second", "edited")]
    public void SwitchingWithUnsavedChanges_DoesWhatWasChosen(UnsavedChoice choice, string shown, string stored)
    {
        TwoSaved();
        var page = Page(choice);
        page.Name = "edited";

        page.SelectedProfile = page.Profiles[1];

        Assert.Equal(shown, page.Name);
        Assert.Equal(choice == UnsavedChoice.Cancel ? "a" : "b", page.SelectedProfile!.Profile.Id);
        Assert.Equal(stored, GnomeRemoteDesktopStore.Read(Data).Profiles[0].Name);
    }

    [Fact]
    public void NewConnection_AsksOnlyWhenSomethingWasChanged_AndASaveThatFailsStays()
    {
        TwoSaved();
        var page = Page(UnsavedChoice.Save);
        page.AskUnsaved = () => throw new InvalidOperationException("asked");
        page.SelectedProfile = page.Profiles[1];
        page.NewCommand.Execute(null);
        page.NewCommand.Execute(null);

        page.AskUnsaved = () => UnsavedChoice.Save;
        page.Host = "half";
        page.NewCommand.Execute(null);

        Assert.Equal("half", page.Host);
        Assert.NotEqual("", page.NameError);
        page.Name = "x";
        Assert.Equal("", page.NameError);
    }

    [Fact]
    public void InvalidNumber_IsMarkedInsteadOfSavingTheOldOne()
    {
        TwoSaved();
        var page = Page();
        page.PortText = "33a9";

        Assert.False(page.SaveCurrent());
        Assert.NotEqual("", page.PortError);
    }

    [Fact]
    public void Vnc_KeepsNoPassword_AndSaysWhenNoViewerIsThere()
    {
        TwoSaved();
        var page = Page();
        page.Type = RemoteType.Vnc;
        page.ConnectCommand.Execute(null);

        Assert.True(page.VncMissing);
        Assert.Empty(_credentialCalls);
        Assert.True(page.SaveCurrent());
        var saved = GnomeRemoteDesktopStore.Read(Data).Profiles[0];
        Assert.Equal((RemoteType.Vnc, 5900, false, 1920), (saved.Type, saved.Port, saved.PasswordSaved, saved.DesktopWidth));
    }
}
