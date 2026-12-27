using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace OwOWinDeployer.Core.Tests;

/// <summary>`owowindeployer export` writes this computer's settings into configs/. What goes into the public repository
/// must not name anyone's user folder; use %USERPROFILE% there.</summary>
public class ShippedConfigTests
{
    private static readonly Regex UserFolder = new(@"\b[A-Za-z]:[\\/]+Users[\\/]+(?!(Public|Default)\b)[^\\/""'<>%$\s]", RegexOptions.IgnoreCase);

    [Fact]
    public void ShippedConfigs_NameNoUserFolder()
    {
        var root = Root();
        var files = Shipped(root);
        Assert.NotEmpty(files);
        var found = files.SelectMany(f => File.ReadLines(Path.Combine(root, f)).Select((line, i) => (line, at: $"{f}:{i + 1}")))
            .Where(l => UserFolder.IsMatch(l.line)).Select(l => l.at);
        Assert.Empty(found);
    }

    [Theory]
    [InlineData(@"""icon"": ""C:\\Users\\someone\\miniconda3\\a.ico""", true)]
    [InlineData(@"cd C:\Users\someone", true)]
    [InlineData("path = d:/users/some.one/tools", true)]
    [InlineData(@"C:\Users\Public\Documents", false)]
    [InlineData(@"%USERPROFILE%\miniconda3", false)]
    [InlineData(@"C:\Users\<name>\Documents", false)]
    public void UserFolders_AreRecognised(string line, bool named) => Assert.Equal(named, UserFolder.IsMatch(line));

    /// <summary>Everything Git would commit. The folder also holds captured private files, which .gitignore keeps out.</summary>
    private static List<string> Shipped(string root)
    {
        // An unpacked source archive has no .git and contains only what was committed.
        if (!Path.Exists(Path.Combine(root, ".git")))
            return Directory.EnumerateFiles(Path.Combine(root, "configs"), "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(root, f)).ToList();
        var info = new ProcessStartInfo("git") { WorkingDirectory = root, RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var a in new[] { "ls-files", "-z", "--cached", "--others", "--exclude-standard", "--", "configs" }) info.ArgumentList.Add(a);
        using var git = Process.Start(info)!;
        var output = git.StandardOutput.ReadToEnd();
        git.WaitForExit();
        Assert.Equal(0, git.ExitCode);
        return output.Split('\0', StringSplitOptions.RemoveEmptyEntries).Where(f => File.Exists(Path.Combine(root, f))).ToList();
    }

    private static string Root([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
}
