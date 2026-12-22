using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using OwOWinDeployer.Core.Net;

namespace OwOWinDeployer.App.Services.Net;

/// <summary>
/// Writes the system hosts file from a non-elevated app: a second copy of this program starts elevated, does
/// this one write and exits, so the running app keeps its state. The elevated side always writes
/// <see cref="HostsFile.SystemPath"/> and nothing else, and only content whose hash was passed on its command
/// line, because the staged file sits in a folder other programs of the user can change.
/// </summary>
internal static class HostsElevatedWriter
{
    public const string Switch = "--write-hosts";
    private const int UserDeclined = 1223;   // ERROR_CANCELLED
    private const int MaxBytes = 4 * 1024 * 1024;

    /// <summary>Returns false when the user declined the UAC prompt; throws when the write itself failed.</summary>
    public static bool Write(byte[] content)
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("The program path is unknown.");
        var staged = Path.Combine(Path.GetTempPath(), "owo-hosts-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllBytes(staged, content);
            using var process = Process.Start(new ProcessStartInfo(exe)
            {
                Arguments = $"{Switch} \"{staged}\" {Convert.ToHexString(SHA256.HashData(content))}",
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            }) ?? throw new InvalidOperationException("The elevated process did not start.");
            process.WaitForExit();
            if (process.ExitCode != 0)
                throw Marshal.GetExceptionForHR(process.ExitCode) ?? new IOException($"Exit code {process.ExitCode}.");
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == UserDeclined) { return false; }
        finally { try { File.Delete(staged); } catch { /* best effort */ } }
    }

    /// <summary>The elevated side. Returns the process exit code: 0, or the HRESULT of the failure.</summary>
    public static int RunElevated(string[] args) => Apply(args, HostsFile.SystemPath);

    internal static int Apply(string[] args, string target)
    {
        try
        {
            if (args.Length != 3) throw new ArgumentException("Unexpected arguments.");
            if (new FileInfo(args[1]).Length > MaxBytes) throw new InvalidDataException("The staged file is too large.");
            var bytes = File.ReadAllBytes(args[1]);
            if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(args[2], StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The staged file was changed.");
            var doc = HostsText.Parse(HostsEncoding.Decode(bytes).Text, "");
            if (doc.Entries.Any(e => HostsRules.CheckEntry(e.Address, e.Host, e.Note).Count > 0))
                throw new InvalidDataException("The staged file has invalid mappings.");
            HostsFile.Replace(target, bytes);
            return 0;
        }
        catch (Exception ex) { return ex.HResult != 0 ? ex.HResult : -1; }
    }
}
