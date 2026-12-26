using System.Diagnostics;
using Microsoft.Win32;
using OwOWinDeployer.App.Services.Sys;
using OwOWinDeployer.App.ViewModels.Sys;
using OwOWinDeployer.App.Views.Sys;
using OwOWinDeployer.Core.I18n;
using OwOWinDeployer.Core.Util;
using Xunit;

namespace OwOWinDeployer.App.Tests;

/// <summary>Everything here works on a registry key and a folder of its own, and runs none of the repairs.</summary>
[Collection("Language")]
public sealed class SystemPagesTests : IDisposable
{
    private readonly string _key = @"Software\OwOWinDeployerTests\" + Guid.NewGuid().ToString("N");
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "owo-sys-" + Guid.NewGuid().ToString("N"));

    public SystemPagesTests() => Directory.CreateDirectory(_folder);
    public void Dispose() { Registry.CurrentUser.DeleteSubKeyTree(_key, false); Directory.Delete(_folder, true); }

    private EnvStore Store => new(Registry.CurrentUser, _key, () => { });
    private EnvVarsViewModel Page() => new(_ => Store, new EnvUndo(Path.Combine(_folder, "undo.dat")));

    [Fact]
    public void EnvVars_SaveAndUndo()
    {
        Store.Apply(new EnvChange[] { new("Path", null, new("Path", @"%SystemRoot%;C:\x", true)), new("OLD_NAME", null, new("OLD_NAME", "1", false)), new("GONE", null, new("GONE", "2", false)) });
        var before = Store.Read();
        using var page = Page();
        Assert.False(page.IsDirty);
        Assert.False(page.CanUndo);

        page.AddCommand.Execute(null);
        page.AddCommand.Execute(null);
        Assert.Equal(new[] { "NEW_VAR_2", "NEW_VAR" }, page.Rows.Take(2).Select(r => r.Name));
        Assert.Null(page.Problem());
        page.Rows[0].Name = " new_var ";
        Assert.NotNull(page.Problem());
        page.Rows[0].Name = "SECOND";
        page.Rows[0].Value = "s3cret-value";
        page.Rows.Single(r => r.Name == "OLD_NAME").Name = "BETTER_NAME";
        page.RemoveCommand.Execute(page.Rows.Single(r => r.Name == "GONE"));
        Assert.Equal(before, Store.Read());   // nothing before the save

        page.Commit(page.Rows.SelectMany(r => r.Changes()).ToList());
        Assert.Equal(new[] { "BETTER_NAME", "NEW_VAR", "Path", "SECOND" }, Store.Read().Select(v => v.Name));
        Assert.Equal(before.Single(v => v.Name == "Path"), Store.Get("Path"));
        Assert.False(page.IsDirty);
        Assert.DoesNotContain("s3cret", File.ReadAllText(Path.Combine(_folder, "undo.dat")));

        using var again = Page();   // after a restart
        var step = new EnvUndo(Path.Combine(_folder, "undo.dat")).Last(false)!;
        again.TakeBack(step, step.Changes.Select(c => new EnvChange(c.Name, c.After, c.Before)).ToList());
        Assert.Equal(before, Store.Read());
    }

    [Theory]
    [InlineData("OWO_DB_PASSWORD", true)]
    [InlineData("GITHUB_TOKEN", true)]
    [InlineData("OPENAI_API_KEY", true)]
    [InlineData("SSH_KEY", true)]
    [InlineData("MONKEY", false)]
    [InlineData("PATH", false)]
    [InlineData("KEYBOARD", false)]
    public void EnvVars_HidesWhatLooksLikeASecret(string name, bool hidden)
    {
        var row = new EnvVarRow(new(name, "value", false), name, () => { });
        Assert.Equal(hidden, row.Shown != "value");
        row.IsRevealed = true;
        Assert.Equal("value", row.Shown);
    }

    [Fact]
    public void PathList_MarksMissingAndRepeatedFolders()
    {
        var paths = new[] { @"%SystemRoot%", _folder, Environment.GetEnvironmentVariable("SystemRoot") + @"\", _folder + @"\nowhere", "" };
        Assert.Equal(new[] { null, null, "env.list.twice", "env.list.missing", null }, paths.Select((_, i) => PathListDialog.Problem(paths, i)));
    }

    [Fact]
    public void Startup_ADeletedEntryComesBack()
    {
        var file = Path.Combine(_folder, "startup.json");
        var entry = new StartupUndo.Removed(false, _key + @"\Run", "Tool", "%ProgramFiles%\\tool.exe", true, _key + @"\Approved", false);
        Assert.True(new StartupUndo(file).Add(entry));
        var undo = new StartupUndo(file);
        Assert.Equal(entry, undo.Last);
        Assert.True(undo.Restore(entry).Ok);
        using (var run = Registry.CurrentUser.OpenSubKey(entry.RunPath)!)
        {
            Assert.Equal(entry.Command, run.GetValue("Tool", null, RegistryValueOptions.DoNotExpandEnvironmentNames));
            Assert.Equal(RegistryValueKind.ExpandString, run.GetValueKind("Tool"));
        }
        using (var approved = Registry.CurrentUser.OpenSubKey(entry.ApprovedPath)!) Assert.Equal(3, ((byte[])approved.GetValue("Tool")!)[0]);
        Assert.Null(new StartupUndo(file).Last);
        Assert.False(undo.Restore(entry).Ok);   // there is one with this name
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(5, true)]
    [InlineData(5, false)]
    public void Repair_SaysWhatReallyHappened(int code, bool counts)
    {
        // The app's words may hold characters that the console shows differently; the code and the frame tell enough.
        var quoted = Path.Combine(_folder, "a file.txt");
        File.WriteAllText(quoted, "");
        var steps = new RepairStep[] { new("cmd /c exit 0"), new($"cmd /c exit {code}", counts), new($"del /q \"{quoted}\""), new("cmd /c exit 0") };
        var info = new ProcessStartInfo("cmd.exe", RepairCommands.Arguments(steps).Replace("/k", "/c")) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.False(File.Exists(quoted));
        var last = output.Trim().Split('\n')[^1];
        Assert.StartsWith("=====", last);
        Assert.Equal(code != 0 && counts, last.Contains($" {code} ====="));
    }

    [Fact]
    public void Repairs_ExplainThemselves_InEveryLanguage()
    {
        var language = Localizer.Current;
        try
        {
            foreach (var code in new[] { "zh", "en", "de" })
            {
                Localizer.SetLanguage(code);
                foreach (var action in RepairCommands.All)
                    foreach (var part in new[] { "title", "detail", "before" }) Assert.True(Localizer.Has($"maint.repair.item.{action.Id}.{part}"), $"{code} {action.Id} {part}");
                // These go through cmd.
                foreach (var key in new[] { "cmdDone", "cmdFailed", "cmdSeeAbove" }) Assert.Equal(-1, Localizer.T("maint.repair." + key).IndexOfAny("&|<>()^%!\"".ToCharArray()));
            }
        }
        finally { Localizer.SetLanguage(language); }
    }
}
