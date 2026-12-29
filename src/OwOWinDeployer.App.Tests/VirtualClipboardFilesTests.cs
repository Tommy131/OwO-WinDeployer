using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows.Threading;
using OwOWinDeployer.App.Services.Clip;
using OwOWinDeployer.App.Services.Link.Files;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public sealed class VirtualClipboardFilesTests
{
    [Fact]
    public void PasteCoverageCountsEachByteOnceAndRequiresEmptyFiles()
    {
        var coverage = new ClipboardCoverage([new("folder", 0, true), new("folder/file", 10, false), new("empty", 0, false)]);
        coverage.Add(1, 7, 3);
        coverage.Add(1, 3, 2);
        coverage.Add(1, 4, 5);
        coverage.Add(1, 3, 7);
        Assert.Equal(7, coverage.Bytes);
        coverage.Add(1, 0, 5);
        Assert.Equal(10, coverage.Bytes);
        Assert.False(coverage.Complete);
        coverage.Add(2, 0, 0);
        coverage.Add(2, 0, 0);
        Assert.True(coverage.Complete);
        Assert.Equal(10, coverage.Bytes);
        Assert.True(new ClipboardCoverage([new("folder", 0, true)]).Complete);
    }

    [Fact]
    public void VirtualStreamCountsShellReadsInsteadOfReadAheadEvenAfterSeeking()
    {
        var coverage = new ClipboardCoverage([new("file", 10, false)]);
        var fetched = 0;
        using var stream = new VirtualFileStream(10, () => ((_, bytes, _) =>
        {
            fetched += bytes.Length;
            return Task.CompletedTask;
        }, null), () => true, default, default, (offset, length) => coverage.Add(0, offset, length));
        var buffer = Marshal.AllocHGlobal(10);
        try
        {
            Assert.Equal(0, stream.Read(buffer, 3, IntPtr.Zero));
            Assert.Equal(10, fetched);
            Assert.Equal(3, coverage.Bytes);
            Assert.Equal(0, stream.Seek(5, 0, IntPtr.Zero));
            Assert.Equal(0, stream.Read(buffer, 5, IntPtr.Zero));
            Assert.False(coverage.Complete);
            Assert.Equal(0, stream.Seek(0, 0, IntPtr.Zero));
            Assert.Equal(0, stream.Read(buffer, 10, IntPtr.Zero));
            Assert.True(coverage.Complete);
            Assert.Equal(10, fetched);
            Assert.Equal(10, coverage.Bytes);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    [Theory]
    [InlineData("../bad")]
    [InlineData("C:/bad")]
    [InlineData("folder\\bad")]
    [InlineData("folder/bad")]
    [InlineData("NUL.txt")]
    public void RejectsUnsafeManifestPaths(string path) =>
        Assert.Throws<FileTransferException>(() => DeviceFiles.ValidateClipboard([new(path, 1, false)]));

    [Fact]
    public void RejectsCollisionsAndInvalidSizes()
    {
        Assert.Throws<FileTransferException>(() => DeviceFiles.ValidateClipboard([new("file", 1, false), new("FILE", 1, false)]));
        Assert.Throws<FileTransferException>(() => DeviceFiles.ValidateClipboard([new("folder", 1, true)]));
        Assert.Throws<FileTransferException>(() => DeviceFiles.ValidateClipboard([new("a", long.MaxValue, false), new("b", 1, false)]));
        Assert.Throws<FileTransferException>(() => DeviceFiles.ValidateClipboard([new("a", -1, false)]));
        Assert.Throws<FileTransferException>(() => DeviceFiles.ValidateClipboard(new ClipboardFile[FilePaths.EntryLimit + 1]));
    }

    [Fact]
    public void SourceVersionDetectsEditsWithTheSameSizeAndWriteTime()
    {
        var directory = Directory.CreateTempSubdirectory("owo-virtual-source-");
        try
        {
            var path = Path.Combine(directory.FullName, "source.txt");
            File.WriteAllText(path, "old");
            var written = File.GetLastWriteTimeUtc(path);
            (long Size, long Written, long Changed, string Identity) original;
            using (var file = FilePaths.OpenSource(path)) original = FilePaths.Snapshot(file);
            File.WriteAllText(path, "new");
            File.SetLastWriteTimeUtc(path, written);
            using var changed = FilePaths.OpenSource(path);
            var current = FilePaths.Snapshot(changed);
            Assert.Equal(original.Size, current.Size);
            Assert.Equal(original.Written, current.Written);
            Assert.NotEqual(original, current);
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task ReleasingTheComStreamDisposesItsReader()
    {
        await OnStaAsync(() =>
        {
            var reader = new TestReader();
            var data = new VirtualClipboardFiles([new("file.txt", 1, false)],
                _ => ((_, _, _, _) => Task.CompletedTask, reader), () => true, default);
            var format = new FORMATETC
            {
                cfFormat = unchecked((short)RegisterClipboardFormat("FileContents")),
                dwAspect = DVASPECT.DVASPECT_CONTENT,
                tymed = TYMED.TYMED_ISTREAM,
                lindex = 0,
            };
            data.GetData(ref format, out var medium);
            Assert.False(reader.Disposed);
            ReleaseStgMedium(ref medium);
            Assert.True(reader.Disposed);
        });
    }

    private sealed class TestReader : IDisposable
    {
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }

    [Fact]
    public async Task ShellCopiesVirtualFilesWithoutUsingTheClipboard()
    {
        var content = Encoding.UTF8.GetBytes("virtual file contents");
        var reads = 0;
        var entries = new ClipboardFile[]
        {
            new("virtual", 0, true),
            new("virtual/nested", 0, true),
            new("virtual/nested/hello.txt", content.Length, false),
            new("virtual/empty", 0, true),
            new("empty.txt", 0, false),
        };
        var data = new VirtualClipboardFiles(entries, _ => ((index, offset, buffer, _) =>
        {
            if (index == 2) content.AsMemory((int)offset, buffer.Length).CopyTo(buffer);
            else if (index != 4) throw new IOException("Unexpected stream");
            Interlocked.Increment(ref reads);
            return Task.CompletedTask;
        }, null), () => true, default);
        var destination = Directory.CreateTempSubdirectory("owo-virtual-files-");
        try
        {
            Assert.Equal(0, reads);
            await OnStaAsync(() => CopyWithShell(data, destination.FullName)).WaitAsync(TimeSpan.FromSeconds(30));
            Assert.True(reads > 0);
            Assert.Equal(content, File.ReadAllBytes(Path.Combine(destination.FullName, "virtual", "nested", "hello.txt")));
            Assert.True(Directory.Exists(Path.Combine(destination.FullName, "virtual", "empty")));
            Assert.Empty(File.ReadAllBytes(Path.Combine(destination.FullName, "empty.txt")));
        }
        finally { destination.Delete(recursive: true); }
    }

    private static Task OnStaAsync(Action action)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                Marshal.ThrowExceptionForHR(OleInitialize(IntPtr.Zero));
                try { action(); }
                finally { OleUninitialize(); }
                done.SetResult();
            }
            catch (Exception ex) { done.SetException(ex); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    private static void CopyWithShell(IDataObject data, string destination)
    {
        var type = Type.GetTypeFromCLSID(new("3AD05575-8857-4850-9277-11B85BDB8E09"), throwOnError: true)!;
        var operation = (IFileOperation)Activator.CreateInstance(type)!;
        try
        {
            var iid = new Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE");
            Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(destination, IntPtr.Zero, ref iid, out var folder));
            try
            {
                const uint silent = 4, noConfirmation = 0x10, noConfirmMkdir = 0x200, noErrorUi = 0x400;
                operation.SetOperationFlags(silent | noConfirmation | noConfirmMkdir | noErrorUi);
                try { operation.CopyItems(data, folder); }
                catch (COMException ex) when (ex.HResult == unchecked((int)0x80040064))
                {
                    // CopyItems on some Windows builds only accepts a PIDL array or CF_HDROP.
                    // File Explorer's folder drop target also accepts FileGroupDescriptorW/FileContents.
                    CopyThroughFolder(data, destination);
                    return;
                }
                operation.PerformOperations();
                operation.GetAnyOperationsAborted(out var aborted);
                Assert.False(aborted);
            }
            finally { Marshal.FinalReleaseComObject(folder); }
        }
        finally { Marshal.FinalReleaseComObject(operation); }
    }

    private static void CopyThroughFolder(IDataObject data, string destination)
    {
        Marshal.ThrowExceptionForHR(SHParseDisplayName(destination, IntPtr.Zero, out var pidl, 0, out _));
        try
        {
            Marshal.ThrowExceptionForHR(SHGetDesktopFolder(out var desktop));
            try
            {
                var iid = typeof(IShellFolder).GUID;
                desktop.BindToObject(pidl, IntPtr.Zero, ref iid, out var folder);
                try { DropIntoFolder(data, folder); }
                finally { Marshal.FinalReleaseComObject(folder); }
            }
            finally { Marshal.FinalReleaseComObject(desktop); }
        }
        finally { Marshal.FreeCoTaskMem(pidl); }
    }

    private static void DropIntoFolder(IDataObject data, IShellFolder folder)
    {
        var iid = typeof(IDropTarget).GUID;
        folder.CreateViewObject(IntPtr.Zero, ref iid, out var target);
        try
        {
            uint effect = 1;
            target.DragEnter(data, 0, 0, ref effect);
            Assert.Equal(1u, effect);
            target.Drop(data, 0, 0, ref effect);
            Assert.Equal(1u, effect);
            WaitForShellOperation((IDataObjectAsyncCapability)data);
        }
        finally { Marshal.FinalReleaseComObject(target); }
    }

    private static void WaitForShellOperation(IDataObjectAsyncCapability data)
    {
        data.InOperation(out var active);
        if (active == 0) return;
        var frame = new DispatcherFrame();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) =>
        {
            data.InOperation(out active);
            frame.Continue = active != 0 && !stop.IsCancellationRequested;
        };
        timer.Start();
        try { Dispatcher.PushFrame(frame); }
        finally { timer.Stop(); }
        Assert.Equal(0, active);
    }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem { }

    [ComImport, Guid("000214E6-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellFolder
    {
        void ParseDisplayName();
        void EnumObjects();
        void BindToObject(IntPtr pidl, IntPtr context, ref Guid iid, out IShellFolder folder);
        void BindToStorage();
        void CompareIDs();
        void CreateViewObject(IntPtr owner, ref Guid iid, out IDropTarget target);
    }

    [ComImport, Guid("00000122-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDropTarget
    {
        void DragEnter(IDataObject data, uint keys, long point, ref uint effect);
        void DragOver(uint keys, long point, ref uint effect);
        void DragLeave();
        void Drop(IDataObject data, uint keys, long point, ref uint effect);
    }

    [ComImport, Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperation
    {
        void Advise();
        void Unadvise();
        void SetOperationFlags(uint flags);
        void SetProgressMessage();
        void SetProgressDialog();
        void SetProperties();
        void SetOwnerWindow();
        void ApplyPropertiesToItem();
        void ApplyPropertiesToItems();
        void RenameItem();
        void RenameItems();
        void MoveItem();
        void MoveItems();
        void CopyItem();
        void CopyItems([MarshalAs(UnmanagedType.Interface)] IDataObject source, IShellItem destination);
        void DeleteItem();
        void DeleteItems();
        void NewItem();
        void PerformOperations();
        void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
    }

    [DllImport("ole32.dll")] private static extern int OleInitialize(IntPtr reserved);
    [DllImport("ole32.dll")] private static extern void OleUninitialize();
    [DllImport("ole32.dll")] private static extern void ReleaseStgMedium(ref STGMEDIUM medium);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormat(string format);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid iid, out IShellItem item);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHParseDisplayName(string path, IntPtr context, out IntPtr pidl, uint mask, out uint attributes);
    [DllImport("shell32.dll")] private static extern int SHGetDesktopFolder(out IShellFolder folder);
}
