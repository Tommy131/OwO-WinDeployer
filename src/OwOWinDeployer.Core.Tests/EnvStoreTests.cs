#pragma warning disable CA1416
using Microsoft.Win32;
using OwOWinDeployer.Core.Util;
using Xunit;

namespace OwOWinDeployer.Core.Tests;

/// <summary>On a key of its own, never on the real variables.</summary>
public sealed class EnvStoreTests : IDisposable
{
    private readonly string _path = @"Software\OwOWinDeployerTests\" + Guid.NewGuid().ToString("N");
    private int _announced;

    private EnvStore Store => new(Registry.CurrentUser, _path, () => _announced++);

    public EnvStoreTests()
    {
        using var key = Registry.CurrentUser.CreateSubKey(_path);
        key.SetValue("Path", @"%SystemRoot%\system32;C:\Tools", RegistryValueKind.ExpandString);
        key.SetValue("TEMP", @"%USERPROFILE%\Temp", RegistryValueKind.ExpandString);
        key.SetValue("PLAIN", "100%", RegistryValueKind.String);
        key.SetValue("NUMBER", 7, RegistryValueKind.DWord);
    }

    public void Dispose() => Registry.CurrentUser.DeleteSubKeyTree(_path, false);

    private Dictionary<string, (object?, RegistryValueKind)> Raw()
    {
        using var key = Registry.CurrentUser.OpenSubKey(_path)!;
        return key.GetValueNames().ToDictionary(n => n, n => (key.GetValue(n, null, RegistryValueOptions.DoNotExpandEnvironmentNames), key.GetValueKind(n)));
    }

    [Fact]
    public void Read_ShowsTheTextAsItIsWritten_AndLeavesOutWhatIsNoText()
        => Assert.Equal(new[] { new EnvValue("Path", @"%SystemRoot%\system32;C:\Tools", true), new("PLAIN", "100%", false), new("TEMP", @"%USERPROFILE%\Temp", true) }, Store.Read());

    [Fact]
    public void ChangingOne_LeavesTheOthersExactlyAsTheyWere_AndCanBeTakenBack()
    {
        var before = Raw();
        var plain = Store.Get("PLAIN")!;
        var changes = new[] { new EnvChange("PLAIN", plain, EnvStore.Make("PLAIN", "new", plain)), new EnvChange("ADDED", null, EnvStore.Make("ADDED", @"%TEMP%\x", null)), new EnvChange("TEMP", Store.Get("TEMP"), null) };
        Assert.Empty(Store.Apply(changes));
        Assert.Equal(1, _announced);
        var after = Raw();
        Assert.Equal(("new", RegistryValueKind.String), after["PLAIN"]);
        Assert.Equal((@"%TEMP%\x", RegistryValueKind.ExpandString), after["ADDED"]);
        Assert.False(after.ContainsKey("TEMP"));
        Assert.Equal(before["Path"], after["Path"]);
        Assert.Equal(before["NUMBER"], after["NUMBER"]);

        Assert.Empty(Store.Apply(changes.Select(c => new EnvChange(c.Name, c.After, c.Before)).ToList()));
        Assert.Equal(before, Raw());
    }

    [Fact]
    public void SomebodyElseWasFaster_NothingIsWritten()
    {
        var (old, temp) = (Store.Get("PLAIN"), Store.Get("TEMP"));
        using (var key = Registry.CurrentUser.OpenSubKey(_path, true)!) key.SetValue("PLAIN", "theirs");
        var before = Raw();
        Assert.Equal(new[] { "PLAIN" }, Store.Apply(new[] { new EnvChange("TEMP", temp, null), new EnvChange("PLAIN", old, new EnvValue("PLAIN", "mine", false)) }));
        Assert.Equal(before, Raw());
        Assert.Equal(0, _announced);
    }

    [Fact]
    public void AddToPath_KeepsTheOldEntriesAndTheKind()
    {
        Assert.True(EnvPath.AddToPath(Store, @"C:\New\"));
        Assert.Equal((@"%SystemRoot%\system32;C:\Tools;C:\New", RegistryValueKind.ExpandString), Raw()["Path"]);
        Assert.False(EnvPath.AddToPath(Store, @"c:\new"));
        Assert.False(EnvPath.AddToPath(Store, Environment.ExpandEnvironmentVariables(@"%SystemRoot%\System32")));
        EnvPath.SetVar(Store, "HOME_DIR", @"C:\Home");
        Assert.Equal(("C:\\Home", RegistryValueKind.String), Raw()["HOME_DIR"]);
    }
}
