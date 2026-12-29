using OwOWinDeployer.App.Services.Net;
using OwOWinDeployer.App.ViewModels.Ftp;
using Xunit;

namespace OwOWinDeployer.App.Tests;

/// <summary>"Show in Explorer" of the FTP page. Explorer is never started: the pane gets a recorder instead.</summary>
public sealed class ExplorerTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("owo-explorer-").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    [Theory]
    [InlineData("", false, "shell:MyComputerFolder")]
    [InlineData("", true, "shell:MyComputerFolder")]
    [InlineData(@"C:\", false, @"C:\")]
    [InlineData(@"D:\", true, @"/select,D:\")]
    [InlineData(@"C:\a b\x,y & (1) 'q' 100%.txt", true, @"/select,""C:\a b\x,y & (1) 'q' 100%.txt""")]
    [InlineData(@"C:\a,b", false, @"""C:\a,b""")]
    [InlineData(@"C:\folder\", false, @"""C:\folder""")]
    [InlineData(@"\\server\share\", false, @"""\\server\share""")]
    public void TheArguments(string path, bool select, string expected)
        => Assert.Equal(expected, ShellOps.ExplorerArguments(path, select));

    [Fact]
    public void ALongPath_IsKeptWhole()
    {
        var path = @"C:\" + string.Join('\\', Enumerable.Repeat(new string('n', 100), 4));
        Assert.Equal($"/select,\"{path}\"", ShellOps.ExplorerArguments(path, true));
    }

    [Fact]
    public async Task FileFolderEmptyAreaSeveralAndMissing()
    {
        var file = Path.Combine(_dir, "a, b.txt");
        var folder = Directory.CreateDirectory(Path.Combine(_dir, "sub")).FullName;
        File.WriteAllText(file, "x");
        var (pane, started, reports) = Pane();
        await pane.NavigateAsync(_dir);
        var fileRow = pane.Entries.Single(r => r.Path == file);
        var folderRow = pane.Entries.Single(r => r.Path == folder);

        pane.ShowInExplorer(fileRow);
        pane.ShowInExplorer(folderRow);
        pane.ShowInExplorer(null);
        pane.SetSelection([folderRow, fileRow]);
        pane.ShowInExplorer(folderRow);   // several: marked in the folder around it, not opened
        Assert.Equal([$"/select,\"{file}\"", $"\"{folder}\"", $"\"{_dir}\"", $"/select,\"{folder}\""], started);
        Assert.Empty(reports);

        File.Delete(file);
        pane.ShowInExplorer(fileRow);
        Assert.Equal(4, started.Count);
        var (text, failed) = Assert.Single(reports);
        Assert.True(failed);
        Assert.Contains(file, text);
    }

    [Fact]
    public async Task TheDriveList()
    {
        var (pane, started, reports) = Pane();
        await pane.NavigateAsync("");
        var root = Path.GetPathRoot(_dir)!;
        pane.ShowInExplorer(null);
        pane.ShowInExplorer(pane.Entries.First(r => string.Equals(r.Path, root, StringComparison.OrdinalIgnoreCase)));
        Assert.Equal(["shell:MyComputerFolder", pane.Entries.First(r => string.Equals(r.Path, root, StringComparison.OrdinalIgnoreCase)).Path], started);
        Assert.Empty(reports);
    }

    private static (FtpLocalPaneViewModel, List<string>, List<(string, bool)>) Pane()
    {
        var started = new List<string>();
        var reports = new List<(string, bool)>();
        var pane = new FtpLocalPaneViewModel { StartExplorer = started.Add };
        pane.Reported += (text, failed, _) => reports.Add((text, failed));
        return (pane, started, reports);
    }
}
