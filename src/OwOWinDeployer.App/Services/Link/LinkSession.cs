using System.Threading.Channels;

namespace OwOWinDeployer.App.Services.Link;

internal sealed class LinkSession(LinkWire wire, LinkTrust trust, bool preferred)
{
    private sealed record Write(LinkKind Kind, int Value, string? Feature, ReadOnlyMemory<byte> Bytes,
        TaskCompletionSource<bool>? Done)
    {
        public int Stream, Offset;
    }

    private readonly Channel<Write> _out = Channel.CreateBounded<Write>(new BoundedChannelOptions(16) { SingleReader = true });
    private readonly SemaphoreSlim[] _sending = LinkFeatures.Names.Select(_ => new SemaphoreSlim(1, 1)).ToArray();
    public LinkWire Wire { get; } = wire;
    public LinkTrust Trust { get; } = trust;
    public bool Preferred { get; } = preferred;
    public int RemoteAllowed { get; set; }
    public int Open { get; set; }
    public int[] Epochs { get; } = new int[LinkFeatures.Names.Length];

    public SemaphoreSlim Sending(int index) => _sending[index];
    public bool Permissions(int allowed) => _out.Writer.TryWrite(new(LinkKind.Permissions, allowed, null, default, null));
    public bool Pong(int nonce) => _out.Writer.TryWrite(new(LinkKind.Pong, nonce, null, default, null));

    private readonly object _probeGate = new();
    private (int Nonce, TaskCompletionSource<bool> Done)? _probe;
    private static int _nonce;

    public async Task<bool> IsAliveAsync(CancellationToken ct)
    {
        Task<bool> reply;
        lock (_probeGate)
        {
            if (_probe == null)
            {
                var nonce = Interlocked.Increment(ref _nonce);
                var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                if (!_out.Writer.TryWrite(new(LinkKind.Ping, nonce, null, default, null))) return false;
                _probe = (nonce, done);
            }
            reply = _probe.Value.Done.Task;
        }
        try { return await reply.WaitAsync(TimeSpan.FromSeconds(2), ct); }
        catch (TimeoutException) { return false; }
    }

    public void OnPong(int nonce)
    {
        lock (_probeGate)
            if (_probe is { } probe && probe.Nonce == nonce)
            {
                _probe = null;
                probe.Done.TrySetResult(true);
            }
    }

    public Task<bool> SendAsync(string feature, ReadOnlyMemory<byte> bytes) => Queue(LinkKind.Data, feature, bytes);
    public Task<bool> RevokeAsync() => Queue(LinkKind.Unpair, null, default);

    private Task<bool> Queue(LinkKind kind, string? feature, ReadOnlyMemory<byte> bytes)
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        return _out.Writer.TryWrite(new(kind, 0, feature, bytes, done)) ? done.Task : Task.FromResult(false);
    }

    public async Task WriteAsync(CancellationToken ct)
    {
        var pending = new Queue<Write>();
        var nextStream = 0;
        try
        {
            while (pending.Count != 0 || await _out.Reader.WaitToReadAsync(ct))
            {
                // Admit newly queued work between chunks, then give every active feature a turn.
                for (var i = 0; i < 16 && _out.Reader.TryRead(out var entry); i++)
                {
                    if (entry.Feature != null) { pending.Enqueue(entry); continue; }
                    var sent = false;
                    try
                    {
                        using var timeout = Timeout(ct);
                        await Wire.WriteControlAsync(entry.Kind, entry.Value, timeout.Token);
                        sent = true;
                    }
                    finally { entry.Done?.TrySetResult(sent); }
                }
                if (!pending.TryPeek(out var write)) continue;
                using var deadline = Timeout(ct);
                if (write.Stream == 0)
                {
                    write.Stream = ++nextStream;
                    if (write.Stream == 0) write.Stream = ++nextStream;
                    await Wire.BeginDataAsync(write.Feature!, write.Bytes.Length, deadline.Token, write.Stream);
                }
                else
                {
                    var size = Math.Min(LinkWire.ChunkBytes, write.Bytes.Length - write.Offset);
                    await Wire.WriteChunkAsync(write.Stream, write.Bytes.Slice(write.Offset, size), deadline.Token);
                    write.Offset += size;
                }
                pending.Dequeue();
                if (write.Offset == write.Bytes.Length) write.Done?.TrySetResult(true);
                else pending.Enqueue(write);
            }
        }
        catch (Exception ex) when (LinkWire.IsLinkError(ex)) { }
        finally
        {
            Close();
            foreach (var write in pending) write.Done?.TrySetResult(false);
            while (_out.Reader.TryRead(out var write)) write.Done?.TrySetResult(false);
        }
    }

    private static CancellationTokenSource Timeout(CancellationToken ct)
    {
        var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(LinkWire.TransferTimeout);
        return deadline;
    }

    public void Close()
    {
        if (!_out.Writer.TryComplete()) return;
        lock (_probeGate) _probe?.Done.TrySetResult(false);
        Wire.Dispose();
    }
}
