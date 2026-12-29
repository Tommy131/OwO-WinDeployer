using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using OwOWinDeployer.App.Services.Link.Files;
using IDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;
using ClipboardRead = System.Func<int, long, System.Memory<byte>, System.Threading.CancellationToken, System.Threading.Tasks.Task>;

namespace OwOWinDeployer.App.Services.Clip;

[ComVisible(true), Guid("3D8B0590-F691-11D2-8EA9-006097DF5BD4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IDataObjectAsyncCapability
{
    [PreserveSig] int SetAsyncMode(int enabled);
    [PreserveSig] int GetAsyncMode(out int enabled);
    [PreserveSig] int StartOperation(IntPtr bindContext);
    [PreserveSig] int InOperation(out int active);
    [PreserveSig] int EndOperation(int result, IntPtr bindContext, uint effects);
}

[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
internal sealed class VirtualClipboardFiles(ClipboardFile[] entries,
    Func<CancellationToken, (ClipboardRead Read, IDisposable? Owner)> open, Func<bool> online, CancellationToken lifetime,
    Func<bool, DeviceFiles.ClipboardPaste>? openPaste = null)
    : StandardOleMarshalObject, IDataObject, IDataObjectAsyncCapability
{
    private const int FormatError = unchecked((int)0x80040064), IndexError = unchecked((int)0x80040068),
        MediumError = unchecked((int)0x80040069), AspectError = unchecked((int)0x8004006B),
        NoAdvise = unchecked((int)0x80040003);
    private static readonly short Descriptors = Format("FileGroupDescriptorW"), Contents = Format("FileContents"),
        PreferredEffect = Format(ClipboardMonitor.DropEffectFormat), LocalOnly = Format(ClipboardMonitor.LocalOnlyFormat);
    private static readonly short PerformedEffect = Format("Performed DropEffect"), PasteSucceeded = Format("Paste Succeeded");
    private int _async = 1;
    private CancellationTokenSource? _operation;
    private (ClipboardRead? Read, IDisposable? Owner) _operationReader;
    private DeviceFiles.ClipboardPaste? _paste;
    private bool _syncDescriptors;
    private byte[]? _descriptors;

    public void GetData(ref FORMATETC format, out STGMEDIUM medium)
    {
        Marshal.ThrowExceptionForHR(Check(format, probe: false));
        if (format.cfFormat == Contents)
        {
            var index = format.lindex;
            var operation = _operation?.Token ?? default;
            var shared = _operationReader.Read;
            if (openPaste != null && _operation == null && _paste == null)
                _paste = openPaste(false);
            var paste = _paste;
            var stream = new VirtualFileStream(entries[index].Size, () =>
            {
                if (paste != null)
                    return ((offset, buffer, token) => paste.ReadAsync(index, offset, buffer, token), null);
                var (read, owner) = shared == null ? open(lifetime) : (shared, null);
                return ((offset, buffer, token) => read(index, offset, buffer, token), owner);
            }, online, lifetime, operation,
                paste == null ? null : (offset, length) => paste.Delivered(index, offset, length));
            try
            {
                stream.VerifyEmptyFile();
                medium = new() { tymed = TYMED.TYMED_ISTREAM, unionmember = VirtualStreamCom.Create(stream) };
            }
            catch { stream.Dispose(); throw; }
            return;
        }

        if (format.cfFormat == Descriptors && _operation == null)
        {
            _syncDescriptors = true;
            if (_paste?.Ended == true) _paste = null;
        }
        var bytes = format.cfFormat == Descriptors ? _descriptors ??= BuildDescriptors(entries)
            : format.cfFormat == PreferredEffect ? new byte[] { 1, 0, 0, 0 } : new byte[4];
        var handle = GlobalAlloc(0x0002, (nuint)bytes.Length);
        if (handle == IntPtr.Zero) throw new OutOfMemoryException();
        var memory = GlobalLock(handle);
        if (memory == IntPtr.Zero)
        {
            GlobalFree(handle);
            throw new OutOfMemoryException();
        }
        try { Marshal.Copy(bytes, 0, memory, bytes.Length); }
        finally { GlobalUnlock(handle); }
        medium = new() { tymed = TYMED.TYMED_HGLOBAL, unionmember = handle };
    }

    private static byte[] BuildDescriptors(ClipboardFile[] entries)
    {
        const int descriptorSize = 592;
        var bytes = new byte[4 + descriptorSize * entries.Length];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, entries.Length);
        for (var i = 0; i < entries.Length; i++)
        {
            var entry = entries[i];
            var descriptor = bytes.AsSpan(4 + i * descriptorSize, descriptorSize);
            const uint unicode = 0x80000000, attributes = 4, size = 0x40, progress = 0x4000;
            BinaryPrimitives.WriteUInt32LittleEndian(descriptor, unicode | attributes | progress | (entry.Directory ? 0 : size));
            BinaryPrimitives.WriteUInt32LittleEndian(descriptor[36..], entry.Directory ? 0x10u : 0x80u);
            BinaryPrimitives.WriteUInt32LittleEndian(descriptor[64..], (uint)(entry.Size >> 32));
            BinaryPrimitives.WriteUInt32LittleEndian(descriptor[68..], (uint)entry.Size);
            Encoding.Unicode.GetBytes(entry.Path.Replace('/', '\\'), descriptor[72..]);
        }
        return bytes;
    }

    public int QueryGetData(ref FORMATETC format) => Check(format, probe: true);

    private int Check(FORMATETC format, bool probe)
    {
        if (format.dwAspect != DVASPECT.DVASPECT_CONTENT) return AspectError;
        if (format.cfFormat == Contents)
        {
            if ((format.tymed & TYMED.TYMED_ISTREAM) == 0) return MediumError;
            if (probe && format.lindex == -1) return 0;
            return (uint)format.lindex < entries.Length && !entries[format.lindex].Directory ? 0 : IndexError;
        }
        if (format.cfFormat != Descriptors && format.cfFormat != PreferredEffect && format.cfFormat != LocalOnly) return FormatError;
        return (format.tymed & TYMED.TYMED_HGLOBAL) != 0 ? 0 : MediumError;
    }

    public IEnumFORMATETC EnumFormatEtc(DATADIR direction)
    {
        if (direction != DATADIR.DATADIR_GET) throw new COMException(null, unchecked((int)0x80004001));
        return new Formats([Describe(Descriptors), Describe(Contents, TYMED.TYMED_ISTREAM), Describe(PreferredEffect), Describe(LocalOnly)]);
    }

    private static FORMATETC Describe(short format, TYMED medium = TYMED.TYMED_HGLOBAL) =>
        new() { cfFormat = format, dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = -1, tymed = medium };

    public void GetDataHere(ref FORMATETC format, ref STGMEDIUM medium) => throw new COMException(null, MediumError);
    public int GetCanonicalFormatEtc(ref FORMATETC format, out FORMATETC canonical)
    {
        canonical = format;
        canonical.ptd = IntPtr.Zero;
        return 0x00040130; // DATA_S_SAMEFORMATETC
    }

    public void SetData(ref FORMATETC format, ref STGMEDIUM medium, bool release)
    {
        try
        {
            if (openPaste == null || _operation != null || medium.tymed != TYMED.TYMED_HGLOBAL
                || (format.cfFormat != PerformedEffect && format.cfFormat != PasteSucceeded)
                || GlobalSize(medium.unionmember) < sizeof(int)) return;
            var pointer = GlobalLock(medium.unionmember);
            if (pointer == IntPtr.Zero) return;
            int effect;
            try { effect = Marshal.ReadInt32(pointer); }
            finally { GlobalUnlock(medium.unionmember); }
            if (_paste == null && _syncDescriptors && entries.All(entry => entry.Directory))
            {
                _paste = openPaste(false);
                _ = _paste.StartAsync();
            }
            _syncDescriptors = false;
            if (_paste is { } paste)
            {
                _paste = null;
                _ = paste.EndAsync((effect & 1) != 0 ? FileResult.Complete : FileResult.Cancelled);
            }
        }
        finally { if (release) ReleaseStgMedium(ref medium); }
    }

    public int DAdvise(ref FORMATETC format, ADVF flags, IAdviseSink sink, out int connection) { connection = 0; return NoAdvise; }
    public void DUnadvise(int connection) => throw new COMException(null, NoAdvise);
    public int EnumDAdvise(out IEnumSTATDATA? enumerator) { enumerator = null; return NoAdvise; }

    public int SetAsyncMode(int enabled) { _async = enabled; return 0; }
    public int GetAsyncMode(out int enabled) { enabled = _async; return 0; }
    public int StartOperation(IntPtr bindContext)
    {
        if (_operation != null) return 0;
        _syncDescriptors = false;
        _operation = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        if (openPaste == null) _operationReader = open(_operation.Token);
        else
        {
            if (_paste is { } previous) _ = previous.EndAsync(FileResult.Cancelled);
            _paste = openPaste(true);
            _ = _paste.StartAsync();
        }
        return 0;
    }
    public int InOperation(out int active) { active = _operation == null ? 0 : 1; return 0; }
    public int EndOperation(int result, IntPtr bindContext, uint effects)
    {
        if (_operation != null && _paste is { } paste)
        {
            _paste = null;
            var outcome = result switch
            {
                1 or unchecked((int)0x80004004) or unchecked((int)0x800704C7)
                    or unchecked((int)0x80270000) => FileResult.Cancelled,
                < 0 => FileResult.Write,
                _ => (effects & 1) != 0 ? FileResult.Complete : FileResult.Cancelled,
            };
            _ = paste.EndAsync(outcome);
        }
        _operation?.Cancel();
        _operationReader.Owner?.Dispose();
        _operationReader = default;
        _operation?.Dispose();
        _operation = null;
        return 0;
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class Formats(FORMATETC[] formats, int index = 0) : IEnumFORMATETC
    {
        public int Next(int count, FORMATETC[] result, int[]? fetched)
        {
            var take = Math.Min(count, formats.Length - index);
            Array.Copy(formats, index, result, 0, take);
            index += take;
            if (fetched is { Length: > 0 }) fetched[0] = take;
            return take == count ? 0 : 1;
        }

        public int Skip(int count)
        {
            var take = Math.Min(count, formats.Length - index);
            index += take;
            return take == count ? 0 : 1;
        }

        public int Reset() { index = 0; return 0; }
        public void Clone(out IEnumFORMATETC clone) => clone = new Formats(formats, index);
    }

    private static short Format(string name) => unchecked((short)RegisterClipboardFormat(name));

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterClipboardFormat(string format);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalAlloc(uint flags, nuint bytes);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr handle);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr handle);
    [DllImport("kernel32.dll")] private static extern nuint GlobalSize(IntPtr handle);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalFree(IntPtr handle);
    [DllImport("ole32.dll")] private static extern void ReleaseStgMedium(ref STGMEDIUM medium);
}
