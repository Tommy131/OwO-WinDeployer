using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using OwOWinDeployer.App.Services.Launch;
using OwOWinDeployer.App.Services.Software;
using OwOWinDeployer.App.Services.Sys;
using OwOWinDeployer.App.ViewModels.Launch;
using OwOWinDeployer.App.ViewModels.Shell;
using OwOWinDeployer.App.ViewModels.Sys;
using OwOWinDeployer.Core;
using OwOWinDeployer.Core.I18n;
using OwOWinDeployer.Core.Models;
using Xunit;

namespace OwOWinDeployer.App.Tests;

/// <summary>Nothing here ends a process or starts a program; files live in a temporary folder.</summary>
[Collection("Language")]
public sealed class ProcessLaunchPathTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("owo-line-p-").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    private static readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    private static int Here => ProcessControl.CurrentSessionId;

    [Fact]
    public void Processes_AreSortedIntoLevels()
    {
        ProcLevel Level(string name, string? path, int session) => ProcessControl.Level(1234, name, path, session);
        Assert.Equal(ProcLevel.Critical, Level("lsass", null, 0));
        Assert.Equal(ProcLevel.Critical, Level("csrss", Path.Combine(Windows, "System32", "csrss.exe"), 0));
        Assert.Equal(ProcLevel.Normal, Level("svchost", @"C:\Tools\svchost.exe", Here));
        Assert.Equal(ProcLevel.System, Level("explorer", Path.Combine(Windows, "explorer.exe"), Here));
        Assert.Equal(ProcLevel.System, Level("dwm", null, Here));
        Assert.Equal(ProcLevel.System, Level("spoolsv", null, 0));
        Assert.Equal(ProcLevel.Normal, Level("cmd", Path.Combine(Windows, "System32", "cmd.exe"), Here));
        Assert.Equal(ProcLevel.Normal, Level("game", null, Here));
    }

    [Fact]
    public void Failures_HaveAReason()
    {
        Assert.Equal(KillResult.Gone, ProcessControl.Why(new ArgumentException(), false));
        Assert.Equal(KillResult.AccessDenied, ProcessControl.Why(new System.ComponentModel.Win32Exception(5), false));
        Assert.Equal(KillResult.Protected, ProcessControl.Why(new System.ComponentModel.Win32Exception(5), true));
        Assert.Equal(KillResult.AccessDenied, ProcessControl.Why(new AggregateException(new System.ComponentModel.Win32Exception(5)), false));
    }

    private static List<(string, string, CatalogItem?, List<ProcItem>)> Sample(params (string Name, int Pid, long Mem)[] procs)
        => procs.GroupBy(p => p.Name)
            .Select(g => (g.Key, g.Key, (CatalogItem?)null, g.Select(p => new ProcItem(p.Pid, p.Name, p.Mem, null, TimeSpan.Zero, Here)).ToList()))
            .ToList();

    [Fact]
    public void Groups_ShowTotals_SortAndSearch_AndHoldTheirPlaceUnderTheMouse()
    {
        using var page = new ProcessManagerViewModel();
        page.ApplySample(Sample(("beta", 1, 10 << 20), ("alpha", 2, 5 << 20), ("alpha", 3, 2 << 20)));
        Assert.Equal(["beta", "alpha"], page.Groups.Select(g => g.Name));
        Assert.Equal(7L << 20, page.Groups[1].TotalMem);

        page.HoldOrder = true;
        page.ApplySample(Sample(("beta", 1, 1 << 20), ("alpha", 2, 50 << 20), ("alpha", 3, 2 << 20)));
        Assert.Equal(["beta", "alpha"], page.Groups.Select(g => g.Name));
        page.HoldOrder = false;
        page.ApplySample(Sample(("beta", 1, 1 << 20), ("alpha", 2, 50 << 20), ("alpha", 3, 2 << 20)));
        Assert.Equal(["alpha", "beta"], page.Groups.Select(g => g.Name));

        page.SortIndex = 2;
        page.SearchText = "BET";
        Assert.Equal([false, true], page.Groups.Select(g => g.IsShown));
        page.SearchText = "3";   // a PID
        Assert.Equal([true, false], page.Groups.Select(g => g.IsShown));
        page.SearchText = "nothing";
        Assert.True(page.HasNoMatch);
    }

    [Fact]
    public void Ending_WarnsForSystem_SkipsCritical_AndReportsPartialSuccess()
    {
        using var page = new ProcessManagerViewModel();
        var asked = new List<string>();
        var told = new List<string>();
        var ended = new List<int>();
        page.Confirm = (body, _) => { asked.Add(body); return true; };
        page.Tell = (body, _) => told.Add(body);
        page.Kill = pid => { ended.Add(pid); return pid == 2 ? KillResult.AccessDenied : KillResult.Ended; };
        page.ApplySample(Sample(("lsass", 9, 1), ("app", 1, 1), ("app", 2, 1), ("dwm", 3, 1)));
        AppProcGroupViewModel Group(string name) => page.Groups.Single(g => g.Name == name);

        Assert.False(Group("lsass").CanEnd);
        page.EndProcessCommand.Execute(Group("lsass").Processes[0]);
        page.EndAllCommand.Execute(Group("lsass"));
        Assert.Empty(ended);
        Assert.Empty(asked);

        page.EndAllCommand.Execute(Group("app"));
        Assert.Contains("1", Assert.Single(told));
        Assert.Contains(ProcessControl.Describe(KillResult.AccessDenied), told[0]);
        var plain = asked[^1];

        page.EndProcessCommand.Execute(Group("dwm").Processes[0]);
        Assert.StartsWith(Localizer.Format("proc.endOne.confirm", "dwm", 3), asked[^1]);
        Assert.True(asked[^1].Length > Localizer.Format("proc.endOne.confirm", "dwm", 3).Length);
        Assert.Equal(Localizer.Format("proc.endAll.confirm", "app", 2), plain);
        Assert.Single(told);
    }

    [Fact]
    public void OldLauncherFile_Loads_AndAFolderStaysAnAppEntry()
    {
        var old = JsonSerializer.Deserialize<LaunchConfig>("""{"Version":1,"Items":[{"Id":"1","Title":"t","Target":"x.exe","Kind":"App","Done":true}]}""", LaunchStore.Opt)!;
        Assert.False(old.Items[0].IsFolder);
        Assert.DoesNotContain("IsFolder", JsonSerializer.Serialize(old, LaunchStore.Opt));

        var json = JsonSerializer.Serialize(new LaunchItem { Target = _folder, IsFolder = true }, LaunchStore.Opt);
        Assert.Contains("\"Kind\": \"App\"", json);
        Assert.True(JsonSerializer.Deserialize<LaunchItem>(json, LaunchStore.Opt)!.Clone().IsFolder);
    }

    [Fact]
    public async Task LaunchTargets_AreChecked()
    {
        var file = Path.Combine(_folder, "tool.exe");
        File.WriteAllText(file, "");
        var gone = Path.Combine(_folder, "gone.exe");
        Assert.False(LaunchRunner.IsMissing(new() { Target = $"\"{file}\"" }));
        Assert.True(LaunchRunner.IsMissing(new() { Target = gone }));
        Assert.True(LaunchRunner.IsMissing(new() { Target = file, IsFolder = true }));
        Assert.False(LaunchRunner.IsMissing(new() { Target = "notepad" }));
        Assert.False(LaunchRunner.IsMissing(new() { Target = gone, Kind = LaunchKind.Command }));

        var row = new LaunchItemViewModel(new() { Target = gone });
        await row.CheckTargetAsync();
        Assert.True(row.IsMissing);

        var psi = LaunchRunner.Build(new() { Target = _folder, IsFolder = true, RunAsAdmin = true })!;
        Assert.Equal(_folder + @"\", psi.FileName);
        Assert.Equal("", psi.Verb);
        Assert.Throws<DirectoryNotFoundException>(() => LaunchRunner.Build(new() { Target = gone, IsFolder = true }));
    }

    [Fact]
    public async Task Folders_AreCheckedWithoutLeavingAnything()
    {
        var file = Path.Combine(_folder, "file.txt");
        File.WriteAllText(file, "");
        Assert.Equal(PathProblem.None, PathCheck.Folder(_folder));
        Assert.Equal(PathProblem.None, PathCheck.Folder($"\"{Path.Combine(_folder, "new", "deeper")}\""));
        Assert.Equal(PathProblem.NotAbsolute, PathCheck.Folder("tools"));
        Assert.Equal(PathProblem.NotAbsolute, PathCheck.Folder("C:tools"));
        Assert.Equal(PathProblem.Invalid, PathCheck.Folder(Path.Combine(_folder, "a|b")));
        Assert.Equal(PathProblem.IsFile, PathCheck.Folder(Path.Combine(file, "below")));
        var free = "ZYXWVUTSRQ".Select(c => $@"{c}:\").First(d => !Directory.Exists(d));
        Assert.Equal(PathProblem.NoDrive, PathCheck.Folder(free + "tools"));
        Assert.Equal([file], Directory.GetFileSystemEntries(_folder));

        var bad = await SettingsViewModel.CheckFoldersAsync(
            ("a", "settings.paths.devRoot", ""), ("b", "settings.paths.toolsDir", free), ("c", "settings.paths.downloadDir", _folder));
        Assert.Equal(["b"], bad.Keys);
    }

    [Fact]
    public void AFolderWithoutWriteRights_IsReported()
    {
        var locked = Directory.CreateDirectory(Path.Combine(_folder, "locked"));
        var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!,
            FileSystemRights.CreateFiles | FileSystemRights.CreateDirectories, AccessControlType.Deny);
        var security = locked.GetAccessControl();
        security.AddAccessRule(rule);
        locked.SetAccessControl(security);
        try
        {
            Assert.Equal(PathProblem.NotWritable, PathCheck.Folder(locked.FullName));
            Assert.Equal(PathProblem.NotWritable, PathCheck.Folder(Path.Combine(locked.FullName, "new")));
        }
        finally
        {
            security.RemoveAccessRule(rule);
            locked.SetAccessControl(security);
        }
    }

    [Fact]
    public void QuotedInstallLocation_WorksForLaunchingAndLeftovers()
    {
        var dir = Directory.CreateDirectory(Path.Combine(_folder, "QuotedApp")).FullName;
        var exe = Path.Combine(dir, "QuotedApp.exe");
        File.WriteAllText(exe, "");
        var values = new Dictionary<string, object> { ["DisplayName"] = "QuotedApp", ["InstallLocation"] = $"\"{dir}\"" };
        var item = new CatalogItem { Id = "quotedapp", Name = "QuotedApp", Install = new() { Method = "exe" } };
        var resolver = new PathResolver(new Dictionary<string, string>());
        Arp.Use(Arp.Entry(name => values.GetValueOrDefault(name))!);
        try
        {
            Assert.Equal(exe, Launcher.ResolveExePath(item, resolver), ignoreCase: true);
            Assert.Equal([dir], LeftoverScanner.Candidates(item, resolver), StringComparer.OrdinalIgnoreCase);
        }
        finally { Arp.Refresh(); }
    }
}
