using System.Runtime.InteropServices;

namespace OwOWinDeployer.App.Services.Sys;

/// <summary>The shell's Recycle Bin across all drives: how much it holds, and emptying it.</summary>
public static class RecycleBin
{
    public static (long Bytes, long Items) Query()
    {
        var info = new QueryInfo { Size = Marshal.SizeOf<QueryInfo>() };
        return SHQueryRecycleBin(null, ref info) == 0 ? (info.Bytes, info.Items) : (0, 0);
    }

    public static bool Empty()
    {
        const uint noConfirmation = 0x1, noProgressUi = 0x2, noSound = 0x4;
        return SHEmptyRecycleBin(IntPtr.Zero, null, noConfirmation | noProgressUi | noSound) == 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct QueryInfo
    {
        public int Size;
        public long Bytes;
        public long Items;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? rootPath, ref QueryInfo info);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? rootPath, uint flags);
}
