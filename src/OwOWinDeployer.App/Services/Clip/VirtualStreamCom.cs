using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace OwOWinDeployer.App.Services.Clip;

// A CCW keeps the managed stream alive until GC. The Shell's final IStream::Release
// must close a stream-owned reader immediately, including when a paste is abandoned.
internal static class VirtualStreamCom
{
    private static readonly Guid Unknown = new("00000000-0000-0000-C000-000000000046");
    private static readonly Guid SequentialStream = new("0C733A30-2A1C-11CE-ADE5-00AA0044773D");
    private static readonly Guid Stream = new("0000000C-0000-0000-C000-000000000046");

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int Query(IntPtr self, in Guid iid, out IntPtr result);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate uint Reference(IntPtr self);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int Buffer(IntPtr self, IntPtr buffer, int count, IntPtr transferred);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int Seek(IntPtr self, long offset, int origin, IntPtr position);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int Size(IntPtr self, long size);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int Copy(IntPtr self, IntPtr target, long count, IntPtr read, IntPtr written);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int Flags(IntPtr self, int flags);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int Revert(IntPtr self);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int Region(IntPtr self, long offset, long count, int type);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int Stat(IntPtr self, out STATSTG stat, int flags);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int Clone(IntPtr self, out IntPtr stream);

    private static readonly Delegate[] Methods =
    [
        (Query)QueryInterface, (Reference)AddRef, (Reference)Release,
        (Buffer)Read,
        (Buffer)((self, buffer, count, written) => Get(self).Stream.Write(buffer, count, written)),
        (Seek)((self, offset, origin, position) => Get(self).Stream.Seek(offset, origin, position)),
        (Size)((self, size) => Get(self).Stream.SetSize(size)),
        (Copy)CopyTo,
        (Flags)((self, flags) => Get(self).Stream.Commit(flags)),
        (Revert)(self => Get(self).Stream.Revert()),
        (Region)((self, offset, count, type) => Get(self).Stream.LockRegion(offset, count, type)),
        (Region)((self, offset, count, type) => Get(self).Stream.UnlockRegion(offset, count, type)),
        (Stat)((IntPtr self, out STATSTG stat, int flags) => Get(self).Stream.Stat(out stat, flags)),
        (Clone)CloneStream,
    ];
    private static readonly IntPtr Vtable = CreateVtable();

    private sealed class State(VirtualFileStream stream)
    {
        public readonly VirtualFileStream Stream = stream;
        public int References = 1;
    }

    private static IntPtr CreateVtable()
    {
        var table = RuntimeHelpers.AllocateTypeAssociatedMemory(typeof(VirtualStreamCom), Methods.Length * IntPtr.Size);
        for (var i = 0; i < Methods.Length; i++)
            Marshal.WriteIntPtr(table, i * IntPtr.Size, Marshal.GetFunctionPointerForDelegate(Methods[i]));
        return table;
    }

    internal static IntPtr Create(VirtualFileStream stream)
    {
        var pointer = Marshal.AllocHGlobal(2 * IntPtr.Size);
        try
        {
            var handle = GCHandle.Alloc(new State(stream));
            Marshal.WriteIntPtr(pointer, Vtable);
            Marshal.WriteIntPtr(pointer, IntPtr.Size, GCHandle.ToIntPtr(handle));
            return pointer;
        }
        catch { Marshal.FreeHGlobal(pointer); throw; }
    }

    private static GCHandle Handle(IntPtr self) => GCHandle.FromIntPtr(Marshal.ReadIntPtr(self, IntPtr.Size));
    private static State Get(IntPtr self) => (State)Handle(self).Target!;

    private static int QueryInterface(IntPtr self, in Guid iid, out IntPtr result)
    {
        result = IntPtr.Zero;
        if (iid != Unknown && iid != SequentialStream && iid != Stream) return unchecked((int)0x80004002);
        AddRef(self);
        result = self;
        return 0;
    }

    private static uint AddRef(IntPtr self) => (uint)Interlocked.Increment(ref Get(self).References);

    private static int Read(IntPtr self, IntPtr buffer, int count, IntPtr read)
    {
        try { return Get(self).Stream.Read(buffer, count, read); }
        catch (Exception ex) { return Marshal.GetHRForException(ex); }
    }

    private static int CopyTo(IntPtr self, IntPtr target, long count, IntPtr read, IntPtr written)
    {
        try { return Get(self).Stream.CopyTo(target, count, read, written); }
        catch (Exception ex) { return Marshal.GetHRForException(ex); }
    }

    private static uint Release(IntPtr self)
    {
        var handle = Handle(self);
        var state = (State)handle.Target!;
        var remaining = Interlocked.Decrement(ref state.References);
        if (remaining == 0)
        {
            try { state.Stream.Dispose(); }
            catch (Exception) { } // IUnknown::Release has no error return.
            finally
            {
                handle.Free();
                Marshal.FreeHGlobal(self);
            }
        }
        return (uint)remaining;
    }

    private static int CloneStream(IntPtr self, out IntPtr result)
    {
        result = IntPtr.Zero;
        VirtualFileStream? clone = null;
        try
        {
            clone = Get(self).Stream.Clone();
            result = Create(clone);
            return 0;
        }
        catch (Exception ex)
        {
            clone?.Dispose();
            return Marshal.GetHRForException(ex);
        }
    }
}
