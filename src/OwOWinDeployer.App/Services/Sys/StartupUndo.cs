using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Services.Sys;

/// <summary>The startup entries last deleted from the registry, so that they can be put back.</summary>
public sealed class StartupUndo
{
    public sealed record Removed(bool Machine, string RunPath, string Name, string Command, bool Expand, string ApprovedPath, bool Enabled);

    private const int Most = 10;
    private readonly string _file;
    private readonly List<Removed> _removed;

    public StartupUndo(string? file = null)
    {
        _file = file ?? Path.Combine(AppPaths.DataRoot, "startup-undo.json");
        _removed = DataFile.Read<List<Removed>>(_file) ?? new();
    }

    public Removed? Last => _removed.LastOrDefault();

    /// <summary>False when it could not be stored; the entry must not be deleted then.</summary>
    public bool Add(Removed entry)
    {
        _removed.Add(entry);
        while (_removed.Count > Most) _removed.RemoveAt(0);
        if (Store()) return true;
        _removed.Remove(entry);
        return false;
    }

    public void Drop(Removed entry) { _removed.Remove(entry); Store(); }

    public (bool Ok, string Msg) Restore(Removed entry)
    {
        try
        {
            var root = entry.Machine ? Registry.LocalMachine : Registry.CurrentUser;
            using var run = root.CreateSubKey(entry.RunPath, true);
            if (run.GetValue(entry.Name) != null) return (false, Localizer.T("startup.undo.exists"));
            run.SetValue(entry.Name, entry.Command, entry.Expand ? RegistryValueKind.ExpandString : RegistryValueKind.String);
            if (!entry.Enabled)
            {
                using var approved = root.CreateSubKey(entry.ApprovedPath, true);
                approved.SetValue(entry.Name, new byte[] { 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary);
            }
            Drop(entry);
            return (true, "");
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException) { return (false, Localizer.T("startup.err.needAdmin")); }
        catch (IOException e) { return (false, e.Message); }
    }

    private bool Store() => DataFile.Write(_file, _removed);
}
