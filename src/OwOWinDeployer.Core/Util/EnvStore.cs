#pragma warning disable CA1416   // The app and the CLI only run on Windows.
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace OwOWinDeployer.Core.Util;

/// <summary>A variable the way the registry holds it. <paramref name="Expand"/>: the text may name other variables
/// (<c>%SystemRoot%</c>), which Windows fills in when a program starts.</summary>
public sealed record EnvValue(string Name, string Raw, bool Expand);

/// <summary>One variable before or after a change; null when it did not or shall not exist.</summary>
public sealed record EnvChange(string Name, EnvValue? Before, EnvValue? After);

/// <summary>
/// The environment variables of the user or the machine, unexpanded. .NET's own
/// <see cref="Environment.GetEnvironmentVariable(string, EnvironmentVariableTarget)"/> hands them out filled in and
/// writes them back as plain text, which turns <c>%SystemRoot%\system32</c> into a fixed path for good.
/// </summary>
public sealed class EnvStore
{
    private readonly RegistryKey _root;
    private readonly string _path;
    private readonly Action _announce;

    public EnvStore(RegistryKey root, string path, Action? announce = null)
        => (_root, _path, _announce) = (root, path, announce ?? Announce);

    public static EnvStore For(bool machine) => machine
        ? new(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment")
        : new(Registry.CurrentUser, "Environment");

    /// <summary>All text variables by name. Anything of another kind is left out and never written.</summary>
    public List<EnvValue> Read()
    {
        using var key = _root.OpenSubKey(_path);
        return key == null ? new() : key.GetValueNames().Select(n => Get(key, n)).OfType<EnvValue>()
            .OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public EnvValue? Get(string name)
    {
        using var key = _root.OpenSubKey(_path);
        return key == null ? null : Get(key, name);
    }

    private static EnvValue? Get(RegistryKey key, string name)
    {
        if (name.Length == 0 || key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not string raw) return null;
        return new(name, raw, key.GetValueKind(name) == RegistryValueKind.ExpandString);
    }

    /// <summary>Writes the changed variables and no others. Returns the names somebody else has changed since they were
    /// read; then nothing was written. Throws when the variables may not be written.</summary>
    public IReadOnlyList<string> Apply(IReadOnlyCollection<EnvChange> changes)
    {
        using var key = _root.CreateSubKey(_path, writable: true);
        var moved = changes.Where(c => !Same(Get(key, c.Name), c.Before)).Select(c => c.Name).ToList();
        if (moved.Count > 0 || changes.Count == 0) return moved;
        foreach (var change in changes)
            if (change.After is { } after) key.SetValue(after.Name, after.Raw, after.Expand ? RegistryValueKind.ExpandString : RegistryValueKind.String);
            else key.DeleteValue(change.Name, throwOnMissingValue: false);
        _announce();
        return moved;
    }

    private static bool Same(EnvValue? a, EnvValue? b) => a?.Raw == b?.Raw && a?.Expand == b?.Expand;

    /// <summary>A variable keeps its kind; a new or changed text with <c>%NAME%</c> in it gets the kind that is filled in.</summary>
    public static EnvValue Make(string name, string raw, EnvValue? before)
        => new(name, raw, before?.Expand == true || System.Text.RegularExpressions.Regex.IsMatch(raw, "%[^%;]+%"));

    /// <summary>Tells the shell, so that programs started from now on get the change. Best effort.</summary>
    private static void Announce()
    {
        const uint settingChange = 0x001A, abortIfHung = 0x0002;
        try { SendMessageTimeout(new IntPtr(0xFFFF), settingChange, IntPtr.Zero, "Environment", abortIfHung, 3000, out _); }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);
}
