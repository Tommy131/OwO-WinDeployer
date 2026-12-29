using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.RegularExpressions;
using OwOWinDeployer.Core.Models;

namespace OwOWinDeployer.App.Services.Fleet;

/// <summary>What a managed computer agrees to do for its controller.</summary>
public static class FleetPolicy
{
    /// <summary>Install methods a controller may trigger. The others run scripts or setup files whose origin
    /// is weaker than a winget manifest, or need a person in front of the machine.</summary>
    public static readonly IReadOnlySet<string> AllowedMethods =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "winget", "winget-bundle" };

    private const int MaxIds = 1000;

    /// <summary>A version as package managers write them: starts with a letter or digit, so it can't be read as an option.</summary>
    public static bool IsVersion(string? text)
        => text != null && Regex.IsMatch(text, @"\A[A-Za-z0-9][A-Za-z0-9 ._+()~-]{0,63}\z");

    /// <summary>Resolve ids against this computer's own catalog, pulling in dependencies. An item is blocked
    /// when it is unknown, uses a method that is not allowed, is asked for in a version that is no version,
    /// or depends on a blocked item.</summary>
    public static (List<CatalogItem> Allowed, List<FleetItem> Blocked) Resolve(Catalog catalog, IEnumerable<string> ids,
        IReadOnlyDictionary<string, string>? versions = null)
    {
        var byId = new Dictionary<string, CatalogItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var i in catalog.Items) byId[i.Id] = i;
        var verdict = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var allowed = new List<CatalogItem>();
        var blocked = new List<FleetItem>();

        bool Visit(string id)
        {
            if (verdict.TryGetValue(id, out var known)) return known;
            verdict[id] = true;   // breaks dependency cycles
            if (!byId.TryGetValue(id, out var item)) return Block(id, id, "fleet.why.unknown");
            if (!AllowedMethods.Contains(item.Install.Method)) return Block(id, item.Name, "fleet.why.method");
            if (versions != null && versions.TryGetValue(item.Id, out var version) && (item.Install.Method != "winget" || !IsVersion(version)))
                return Block(id, item.Name, "fleet.why.version");
            foreach (var dep in item.Depends ?? new List<string>())
                if (!Visit(dep)) return Block(id, item.Name, "fleet.why.depends");
            allowed.Add(item);
            return true;
        }

        bool Block(string id, string name, string why)
        {
            verdict[id] = false;
            blocked.Add(new FleetItem { Id = id, Name = name, Status = FleetItemStatus.Blocked, Message = why });
            return false;
        }

        foreach (var id in ids.Take(MaxIds)) Visit(id);
        return (allowed, blocked);
    }

    /// <summary>Checks the written form of an install root without looking at this computer's disks (managed
    /// computers may have different drives and folders). Returns a localization key, or null.</summary>
    public static string? CheckInstallRootName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "fleet.need.root";
        var root = raw.Trim();
        if (CheckInstallRootSyntax(root) is { } why) return why;
        var full = Path.GetFullPath(root).TrimEnd('\\');
        return IsSystemRoot(full) ? "fleet.root.system" : null;
    }

    private static string? CheckInstallRootSyntax(string root)
    {
        // Only a plain "X:\folder" path: no UNC, no device path, and nothing the path resolver would expand.
        if (root.Length < 4 || !char.IsAsciiLetter(root[0]) || root[1] != ':' || root[2] != '\\'
            || root.IndexOfAny(['$', '%', '"', '<', '>', '|', '?', '*', '/']) >= 0 || root.IndexOf(':', 2) >= 0
            || root.Any(c => c < 32))
            return "fleet.root.path";
        string full;
        try { full = Path.GetFullPath(root).TrimEnd('\\'); }
        catch { return "fleet.root.path"; }
        // GetFullPath also drops trailing dots and spaces, which would let "C:\Windows." name the real folder.
        if (!string.Equals(full, root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) || full.Length < 4)
            return "fleet.root.path";
        return null;
    }

    private static bool IsSystemRoot(string full)
    {
        if (Within(full, Environment.GetFolderPath(Environment.SpecialFolder.Windows))) return true;
        foreach (var folder in new[]
                 {
                     Environment.SpecialFolder.ProgramFiles,
                     Environment.SpecialFolder.ProgramFilesX86,
                     Environment.SpecialFolder.CommonApplicationData,
                 })
        {
            var dir = Environment.GetFolderPath(folder);
            if (!string.IsNullOrEmpty(dir) && string.Equals(full, dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>Why <paramref name="root"/> can't be the install root here (a localization key), or null.</summary>
    /// <param name="ownDirs">Folders the root may neither lie in nor contain (the agent's own).</param>
    /// <param name="usedRoots">Roots this agent has prepared before; those may already hold programs.</param>
    public static string? CheckInstallRoot(string root, IEnumerable<string> ownDirs, IReadOnlyCollection<string> usedRoots,
        Func<string, bool>? isFixedDrive = null)
    {
        if (CheckInstallRootSyntax(root) is { } why) return why;
        var full = Path.GetFullPath(root).TrimEnd('\\');

        if (!(isFixedDrive ?? IsFixed)(full[..3])) return "fleet.root.drive";

        if (IsSystemRoot(full) || ownDirs.Any(d => Within(full, d) || Within(d, full))) return "fleet.root.system";

        for (var dir = new DirectoryInfo(full); dir != null; dir = dir.Parent)
            if (dir.Exists && (dir.Attributes & FileAttributes.ReparsePoint) != 0) return "fleet.root.link";

        if (File.Exists(full)) return "fleet.root.notEmpty";
        if (Directory.Exists(full) && !usedRoots.Contains(full, StringComparer.OrdinalIgnoreCase)
            && Directory.EnumerateFileSystemEntries(full).Any())
            return "fleet.root.notEmpty";
        return null;
    }

    public static bool Within(string path, string folder)
    {
        if (string.IsNullOrEmpty(folder)) return false;
        var f = folder.TrimEnd('\\') + "\\";
        return (path.TrimEnd('\\') + "\\").StartsWith(f, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsFixed(string drive)
    {
        try { return new DriveInfo(drive).DriveType == DriveType.Fixed; }
        catch { return false; }
    }

    /// <summary>A folder only administrators and SYSTEM can read or write (the agent's key and trust list).</summary>
    public static void LockToAdministrators(string path)
    {
        var dir = Directory.CreateDirectory(path);
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var who in new[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid })
            security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(who, null), FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        dir.SetAccessControl(security);
    }

    /// <summary>Create the root with its own permissions: administrators and SYSTEM in full, everyone else
    /// read-only (<paramref name="adminOnly"/>) or allowed to modify. Nothing is inherited from the drive.</summary>
    public static void PrepareRoot(string root, bool adminOnly, bool takeOwnership = true)
    {
        var dir = Directory.CreateDirectory(root);
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        const InheritanceFlags down = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        void Allow(WellKnownSidType who, FileSystemRights rights) => security.AddAccessRule(new FileSystemAccessRule(
            new SecurityIdentifier(who, null), rights, down, PropagationFlags.None, AccessControlType.Allow));
        Allow(WellKnownSidType.LocalSystemSid, FileSystemRights.FullControl);
        Allow(WellKnownSidType.BuiltinAdministratorsSid, FileSystemRights.FullControl);
        Allow(WellKnownSidType.BuiltinUsersSid, adminOnly ? FileSystemRights.ReadAndExecute : FileSystemRights.Modify);
        // An owner can always rewrite the permissions, so a folder a normal user made must change hands.
        if (takeOwnership) security.SetOwner(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
        dir.SetAccessControl(security);
    }
}
