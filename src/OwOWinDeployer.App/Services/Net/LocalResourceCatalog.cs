using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace OwOWinDeployer.App.Services.Net;

/// <summary>A ready local volume the RDP client can share by drive letter.</summary>
public sealed record LocalDriveDevice(string Letter, string Label, string Kind);

/// <summary>A present USB device the RDP client can hand to the remote session.</summary>
/// <param name="IsInput">A keyboard or a mouse hangs on it, often as the receiver of a wireless one.</param>
public sealed record LocalUsbDevice(string InstanceId, string Name, string Kind, string VidPid, bool IsInput = false);

/// <summary>Hardware available for one GNOME RDP connection. Captured on demand so a newly plugged device appears.</summary>
public sealed record LocalResourceSnapshot(
    IReadOnlyList<LocalDriveDevice> Drives,
    IReadOnlyList<LocalUsbDevice> UsbDevices);

/// <summary>Lists local drives and USB devices for the GNOME RDP share picker. Device handles are closed
/// before the method returns so a USB disk can still be ejected.</summary>
public static class LocalResourceCatalog
{
    private const int BusTypeUsb = 7;
    private const uint GenericRead = 0x80000000;
    private const uint IoctlStorageQueryProperty = 0x002D1400;
    private const int DigcfPresent = 0x2;
    private const int DigcfAllClasses = 0x4;
    private const int SpdrpDeviceDesc = 0;
    private const int SpdrpClass = 7;
    private const int SpdrpFriendlyName = 12;
    private const int SpdrpService = 4;

    private static readonly IntPtr InvalidHandle = new(-1);
    private static readonly Regex UsbId = new(
        @"^USB\\VID_([0-9A-F]{4})&PID_([0-9A-F]{4})(?:&[A-Z0-9_]+)*\\[^\\;\r\n""]+$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static LocalResourceSnapshot Capture() => new(ListDrives(), ListUsb());

    public static IReadOnlyList<LocalDriveDevice> ListDrives()
    {
        var drives = new List<LocalDriveDevice>();
        DriveInfo[] found;
        try { found = DriveInfo.GetDrives(); }
        catch { return drives; }

        foreach (var drive in found)
        {
            try
            {
                if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable)) continue;
                if (!drive.IsReady) continue;
                var letter = NormalizeLetter(drive.Name);
                if (letter == null) continue;
                var label = "";
                try { label = drive.VolumeLabel?.Trim() ?? ""; } catch { /* a locked volume still has a letter */ }
                var kind = QueryBusType(letter) == BusTypeUsb
                    ? "usb"
                    : drive.DriveType == DriveType.Removable ? "removable" : "fixed";
                drives.Add(new LocalDriveDevice(letter, label, kind));
            }
            catch { /* skip a volume that disappears while we read it */ }
        }
        return drives
            .GroupBy(d => d.Letter, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(d => d.Letter, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static IReadOnlyList<LocalUsbDevice> ListUsb()
    {
        var devices = new List<LocalUsbDevice>();
        var list = SetupDiGetClassDevs(IntPtr.Zero, "USB", IntPtr.Zero, DigcfPresent | DigcfAllClasses);
        if (list == InvalidHandle || list == IntPtr.Zero) return devices;
        try
        {
            var info = new SpDevInfoData { CbSize = (uint)Marshal.SizeOf<SpDevInfoData>() };
            for (var index = 0; index < 512; index++)
            {
                if (!SetupDiEnumDeviceInfo(list, index, ref info)) break;
                var instanceId = ReadInstanceId(list, ref info);
                if (!UsbId.IsMatch(instanceId)) continue;
                var service = ReadProperty(list, ref info, SpdrpService);
                var className = ReadProperty(list, ref info, SpdrpClass);
                var description = ReadProperty(list, ref info, SpdrpDeviceDesc);
                var friendly = ReadProperty(list, ref info, SpdrpFriendlyName);
                if (IsHubOrController(instanceId, service, className, description, friendly)) continue;
                if (IsLocalKeyboardOrMouse(service, className, description, friendly)) continue;
                // Windows calls most of them "USB Composite Device"; the device itself knows its product name.
                var name = FirstText(ReadReportedName(list, ref info), friendly, description, instanceId);
                var kind = ClassifyUsb(service, className);
                var vidPid = UsbVidPid(instanceId);
                devices.Add(new LocalUsbDevice(instanceId, name, kind, vidPid, HasKeyboardOrMouse(info.DevInst)));
            }
        }
        catch { /* a partial list is still usable */ }
        finally { SetupDiDestroyDeviceInfoList(list); }

        return devices
            .GroupBy(d => d.InstanceId, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Accept only instance ids that can be written into an .rdp value without breaking the line.</summary>
    public static bool TryNormalizeUsbInstanceId(string? value, out string instanceId)
    {
        instanceId = value?.Trim() ?? "";
        if (!UsbId.IsMatch(instanceId)) { instanceId = ""; return false; }
        return true;
    }

    public static string UsbVidPid(string instanceId)
    {
        var match = UsbId.Match(instanceId);
        return match.Success ? match.Groups[1].Value.ToLowerInvariant() + ":" + match.Groups[2].Value.ToLowerInvariant() : "";
    }

    private static string? NormalizeLetter(string name)
    {
        var text = name.Trim().TrimEnd('\\');
        if (text.Length == 1 && char.IsAsciiLetter(text[0])) text += ":";
        if (text.Length != 2 || !char.IsAsciiLetter(text[0]) || text[1] != ':') return null;
        return char.ToUpperInvariant(text[0]) + ":";
    }

    private static bool IsHubOrController(string instanceId, string service, string className, string description, string friendly)
    {
        if (instanceId.Contains("ROOT_HUB", StringComparison.OrdinalIgnoreCase)) return true;
        if (service.Equals("usbhub", StringComparison.OrdinalIgnoreCase) ||
            service.Equals("usbhub3", StringComparison.OrdinalIgnoreCase)) return true;
        var text = description + " " + friendly;
        if (text.Contains("Host Controller", StringComparison.OrdinalIgnoreCase)) return true;
        if (text.Contains("Root Hub", StringComparison.OrdinalIgnoreCase)) return true;
        if (className.Equals("USB", StringComparison.OrdinalIgnoreCase) &&
            text.Contains("Hub", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static bool IsLocalKeyboardOrMouse(string service, string className, string description, string friendly)
    {
        if (service.Equals("kbdhid", StringComparison.OrdinalIgnoreCase) ||
            service.Equals("mouhid", StringComparison.OrdinalIgnoreCase) ||
            service.Equals("kbdclass", StringComparison.OrdinalIgnoreCase) ||
            service.Equals("mouclass", StringComparison.OrdinalIgnoreCase)) return true;
        if (!className.Equals("Keyboard", StringComparison.OrdinalIgnoreCase) &&
            !className.Equals("Mouse", StringComparison.OrdinalIgnoreCase) &&
            !className.Equals("HIDClass", StringComparison.OrdinalIgnoreCase)) return false;
        var text = description + " " + friendly;
        // MATCHED: device names as Windows gives them.
        return text.Contains("Keyboard", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("Mouse", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("键盘", StringComparison.Ordinal) ||
               text.Contains("鼠标", StringComparison.Ordinal);
    }

    private static string ClassifyUsb(string service, string className)
    {
        if (service.Equals("USBSTOR", StringComparison.OrdinalIgnoreCase) ||
            service.Equals("UASPStor", StringComparison.OrdinalIgnoreCase) ||
            className.Equals("DiskDrive", StringComparison.OrdinalIgnoreCase) ||
            className.Equals("CDROM", StringComparison.OrdinalIgnoreCase) ||
            className.Equals("WPD", StringComparison.OrdinalIgnoreCase))
            return "storage";
        if (className.Equals("HIDClass", StringComparison.OrdinalIgnoreCase) ||
            className.Equals("Keyboard", StringComparison.OrdinalIgnoreCase) ||
            className.Equals("Mouse", StringComparison.OrdinalIgnoreCase))
            return "hid";
        return "other";
    }

    private static string FirstText(params string[] values)
        => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim() ?? "";

    private static int QueryBusType(string letter)
    {
        var path = @"\\.\" + letter.TrimEnd('\\');
        foreach (var access in new uint[] { 0, GenericRead })
        {
            var handle = CreateFile(path, access, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (handle == InvalidHandle || handle == IntPtr.Zero) continue;
            try
            {
                var input = new byte[12];
                var output = new byte[512];
                if (!DeviceIoControl(handle, IoctlStorageQueryProperty, input, input.Length, output, output.Length, out var returned, IntPtr.Zero))
                    continue;
                if (returned < 32) continue;
                return output[28];
            }
            catch { return -1; }
            finally { CloseHandle(handle); }
        }
        return -1;
    }

    private static string ReadInstanceId(IntPtr list, ref SpDevInfoData info)
    {
        var buffer = new char[512];
        if (!SetupDiGetDeviceInstanceId(list, ref info, buffer, buffer.Length, out var required))
        {
            if (required <= 1 || required > 4096) return "";
            buffer = new char[required];
            if (!SetupDiGetDeviceInstanceId(list, ref info, buffer, buffer.Length, out _)) return "";
        }
        var text = new string(buffer);
        var end = text.IndexOf('\0');
        return end >= 0 ? text[..end] : text.TrimEnd('\0');
    }

    private static string ReadProperty(IntPtr list, ref SpDevInfoData info, int property)
    {
        var buffer = new byte[512];
        if (!SetupDiGetDeviceRegistryProperty(list, ref info, property, out _, buffer, buffer.Length, out var required))
        {
            if (required <= 2 || required > 8192) return "";
            buffer = new byte[required];
            if (!SetupDiGetDeviceRegistryProperty(list, ref info, property, out _, buffer, buffer.Length, out _)) return "";
        }
        var text = Encoding.Unicode.GetString(buffer);
        var end = text.IndexOf('\0');
        return (end >= 0 ? text[..end] : text).Trim();
    }

    private static string ReadReportedName(IntPtr list, ref SpDevInfoData info)
    {
        var key = BusReportedDeviceDesc;
        var buffer = new byte[512];
        if (!SetupDiGetDeviceProperty(list, ref info, ref key, out var type, buffer, buffer.Length, out _, 0) || type != DevpropTypeString) return "";
        var text = Encoding.Unicode.GetString(buffer);
        var end = text.IndexOf('\0');
        return (end >= 0 ? text[..end] : text).Trim();
    }

    private static bool HasKeyboardOrMouse(uint device, int depth = 0)
    {
        if (depth > 6 || CM_Get_Child(out var child, device, 0) != 0) return false;
        for (var seen = 0; seen < 64; seen++)
        {
            var length = 512;
            var buffer = new byte[length];
            if (CM_Get_DevNode_Registry_Property(child, CmDrpClass, out _, buffer, ref length, 0) == 0
                && Encoding.Unicode.GetString(buffer, 0, Math.Max(0, length)).TrimEnd('\0') is "Keyboard" or "Mouse") return true;
            if (HasKeyboardOrMouse(child, depth + 1)) return true;
            if (CM_Get_Sibling(out child, child, 0) != 0) return false;
        }
        return false;
    }

    private const uint DevpropTypeString = 0x12;
    private const uint CmDrpClass = 8;
    private static readonly DevPropKey BusReportedDeviceDesc = new() { Id = new Guid("540b947e-8b40-45bc-a8a2-6a0b894cbda2"), Pid = 4 };

    [StructLayout(LayoutKind.Sequential)]
    private struct DevPropKey
    {
        public Guid Id;
        public uint Pid;
    }

    [DllImport("setupapi.dll", EntryPoint = "SetupDiGetDevicePropertyW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceProperty(IntPtr deviceInfoSet, ref SpDevInfoData deviceInfoData, ref DevPropKey key, out uint type, byte[] buffer, int bufferBytes, out int requiredBytes, uint flags);

    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Get_Child(out uint child, uint device, uint flags);

    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Get_Sibling(out uint sibling, uint device, uint flags);

    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_DevNode_Registry_PropertyW", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_DevNode_Registry_Property(uint device, uint property, out uint type, byte[] buffer, ref int length, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct SpDevInfoData
    {
        public uint CbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(IntPtr device, uint code, byte[] inBuffer, int inSize, byte[] outBuffer, int outSize, out int returned, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevs(IntPtr classGuid, string? enumerator, IntPtr hwndParent, int flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInfo(IntPtr deviceInfoSet, int memberIndex, ref SpDevInfoData deviceInfoData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInstanceId(IntPtr deviceInfoSet, ref SpDevInfoData deviceInfoData, char[] buffer, int bufferChars, out int requiredChars);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceRegistryProperty(IntPtr deviceInfoSet, ref SpDevInfoData deviceInfoData, int property, out int propertyRegDataType, byte[] buffer, int bufferBytes, out int requiredBytes);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);
}
