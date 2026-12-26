using System.Text.RegularExpressions;
using OwOWinDeployer.Core.DiskClean;
using OwOWinDeployer.Core.I18n;
using OwOWinDeployer.Core.Models;
using OwOWinDeployer.Core.Util;

namespace OwOWinDeployer.Core.Engine;

/// <summary>Decides which folders belong to one program. Everything an uninstall removes goes through here: a folder
/// that other things may live in is never removed as a whole.</summary>
public static class OwnFolder
{
    /// <summary>The user's own folders, system folders, a drive, or the folder tools are installed under.</summary>
    public static bool IsShared(string dir, PathResolver pr)
        => PathGuard.IsShared(dir)
           || pr.Vars.Keys.Select(name => pr.Resolve($"${{{name}}}")).Where(Path.IsPathFullyQualified).Any(root => PathGuard.IsSameOrUnder(root, dir));

    /// <summary>The folder is named after the program ("nginx", "nginx-1.27", "php\8.4.3") and is not a shared one.</summary>
    public static bool IsDedicated(string dir, CatalogItem item, PathResolver pr, string? displayName = null)
    {
        if (IsShared(dir, pr)) return false;
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir));
        var leaf = Path.GetFileName(full);
        if (Names(leaf, item, displayName)) return true;
        return Regex.IsMatch(leaf, @"^v?\d", RegexOptions.IgnoreCase)
               && Path.GetDirectoryName(full) is { } parent && Names(Path.GetFileName(parent), item, displayName);
    }

    /// <summary>The configuration an uninstall may delete on request: the files the catalog lists, or, when it lists
    /// none, a folder only this program uses.</summary>
    public static List<string> ExistingConfig(CatalogItem item, PathResolver pr)
    {
        if (string.IsNullOrWhiteSpace(item.Config?.Target)) return new();
        var target = pr.Resolve(item.Config.Target);
        if (!Path.IsPathFullyQualified(target)) return new();
        if (item.Config.Files is { Count: > 0 } files)
            return files.Select(f => Path.GetFullPath(Path.Combine(target, f)))
                .Where(f => PathGuard.IsSameOrUnder(f, target) && File.Exists(f)).ToList();
        return Directory.Exists(target) && IsDedicated(target, item, pr) ? new() { target } : new();
    }

    /// <summary>Removes an unpacked or cloned program. The whole folder only goes when it is the program's own; else
    /// the files on record go, and without a record nothing does.</summary>
    /// <param name="trash">For tests; the Recycle Bin by default.</param>
    public static StepOutcome Remove(CatalogItem item, string dir, PathResolver pr, Func<IReadOnlyCollection<string>, bool>? trash = null)
    {
        trash ??= Trash.Send;
        if (!Directory.Exists(dir)) return StepOutcome.Done();
        var record = InstallRecord.Load(item.Id, dir);
        var isClone = item.Install.Method == "git";
        if (isClone && !Directory.Exists(Path.Combine(dir, ".git"))) return Refuse(dir);

        var whole = !IsShared(dir, pr)
                    && (IsDedicated(dir, item, pr) || IsCatalogFolder(item, dir, pr) || (isClone && record is { Created: true }))
                    && record is null or { Created: true }
                    && !InstallRecord.HasOthers(item.Id, dir);
        if (whole) return trash(new[] { dir }) ? StepOutcome.Done() : StepOutcome.Fail(Localizer.T("engine.uninstall.deleteInstallDirFail"));
        if (record is null || isClone) return Refuse(dir);

        if (!trash(record.ExistingFiles(dir))) return StepOutcome.Fail(Localizer.T("engine.uninstall.deleteInstallDirFail"));
        record.RemoveEmptyFolders(dir);
        return StepOutcome.Done();
    }

    private static StepOutcome Refuse(string dir) => StepOutcome.Fail(Localizer.Format("engine.uninstall.sharedDir", dir));

    private static bool IsCatalogFolder(CatalogItem item, string dir, PathResolver pr)
        => (item.Install.Method == "git" ? item.Install.Dest : item.Install.ExtractTo) is { } own
           && string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(pr.Resolve(own))),
               Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir)), StringComparison.OrdinalIgnoreCase);

    // The whole name or the name with a version behind it. "GitHub" is not Git's folder, nor "WeChat Files" WeChat's.
    private static bool Names(string folder, CatalogItem item, string? displayName)
    {
        var name = Plain(folder);
        var wingetName = item.Install.Id?.Split('.') is { Length: > 1 } parts ? parts[^1] : null;
        return new[] { item.Id, item.Name, wingetName, displayName }.Select(Plain)
            .Where(own => own.Any(char.IsLetter))
            .Any(own => name.StartsWith(own, StringComparison.Ordinal) && (name.Length == own.Length || char.IsDigit(name[own.Length])));
    }

    private static string Plain(string? text) => new((text ?? "").Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
}
