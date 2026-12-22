using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace OwOWinDeployer.App.Services.Net;

/// <summary>Windows Credential Manager adapter used by mstsc. It never puts a password in an RDP file.</summary>
internal static class WindowsCredentialStore
{
    private const uint Generic = 1;
    private const uint DomainPassword = 2;
    private const uint PersistLocalMachine = 2;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public uint Flags;
        public uint Type;
        public string TargetName;
        public string? Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string UserName;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredWrite(ref Credential credential, uint flags);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredDelete(string target, uint type, uint flags);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr credential);

    public static void Write(string host, int port, string userName, string password)
    {
        if (string.IsNullOrEmpty(password)) return;
        Delete(host, port);
        WriteCredential(GnomeRemoteDesktop.CredentialTarget(host, port), userName, password);
    }

    public static bool Has(string host, int port)
    {
        return HasType(host, port, Generic) || HasType(host, port, DomainPassword);
    }

    public static bool HasGeneric(string host, int port)
        => HasType(host, port, Generic);

    public static bool TryReadPassword(string host, int port, out string password)
    {
        password = "";
        foreach (var type in new[] { Generic, DomainPassword })
        {
            foreach (var target in CredentialTargets(host, port))
            {
                if (!CredRead(target, type, 0, out var pointer)) continue;
                try
                {
                    password = ReadPassword(pointer);
                    if (password.Length > 0) return true;
                }
                finally { CredFree(pointer); }
            }
        }
        return false;
    }

    /// <summary>Moves credentials written by the previous implementation to mstsc's Generic RDP target.</summary>
    public static bool MigrateLegacy(string host, int port, string userName)
    {
        if (HasGeneric(host, port)) return true;
        string? legacyPassword = null;
        foreach (var target in CredentialTargets(host, port))
        {
            if (!CredRead(target, DomainPassword, 0, out var pointer)) continue;
            try
            {
                legacyPassword = ReadPassword(pointer);
            }
            finally { CredFree(pointer); }
            if (legacyPassword.Length > 0) break;
        }

        if (string.IsNullOrEmpty(legacyPassword)) return false;
        try
        {
            Write(host, port, userName, legacyPassword);
            return HasGeneric(host, port);
        }
        catch { return false; }
    }

    public static void Delete(string host, int port)
    {
        foreach (var target in CredentialTargets(host, port))
        {
            try { CredDelete(target, Generic, 0); }
            catch { /* deleting a missing credential is idempotent */ }
            try { CredDelete(target, DomainPassword, 0); }
            catch { /* remove credentials written by older builds too */ }
        }
    }

    private static bool HasType(string host, int port, uint type)
    {
        foreach (var target in CredentialTargets(host, port))
        {
            if (!CredRead(target, type, 0, out var pointer)) continue;
            CredFree(pointer);
            return true;
        }
        return false;
    }

    private static void WriteCredential(string target, string userName, string password)
    {
        var blob = Encoding.Unicode.GetBytes(password);
        var handle = GCHandle.Alloc(blob, GCHandleType.Pinned);
        try
        {
            var credential = new Credential
            {
                Type = Generic,
                TargetName = target,
                UserName = userName,
                CredentialBlob = handle.AddrOfPinnedObject(),
                CredentialBlobSize = (uint)blob.Length,
                Persist = PersistLocalMachine,
            };
            if (!CredWrite(ref credential, 0))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        finally { if (handle.IsAllocated) handle.Free(); }
    }

    private static string ReadPassword(IntPtr pointer)
    {
        var credential = Marshal.PtrToStructure<Credential>(pointer);
        if (credential.CredentialBlob == IntPtr.Zero || credential.CredentialBlobSize == 0 ||
            credential.CredentialBlobSize > int.MaxValue || credential.CredentialBlobSize % 2 != 0)
            return "";

        var bytes = new byte[credential.CredentialBlobSize];
        Marshal.Copy(credential.CredentialBlob, bytes, 0, bytes.Length);
        return Encoding.Unicode.GetString(bytes).TrimEnd('\0');
    }

    private static IEnumerable<string> CredentialTargets(string host, int port)
    {
        var normalized = GnomeRemoteDesktop.CredentialTarget(host, port);
        yield return normalized;

        // Older builds included :3389 in the target. Keep it readable and removable.
        if (port == 3389)
        {
            var defaultPortTarget = GnomeRemoteDesktop.LegacyCredentialTarget(host, port);
            if (!defaultPortTarget.Equals(normalized, StringComparison.OrdinalIgnoreCase))
                yield return defaultPortTarget;
        }
    }
}
