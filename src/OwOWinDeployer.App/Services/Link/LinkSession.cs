using System.Threading.Channels;

using System.Collections.Concurrent;

namespace OwOWinDeployer.App.Services.Link;

internal sealed class LinkSession(LinkWire wire, LinkTrust trust, bool preferred, bool credits)
{
    private sealed record Write(LinkKind Kind, int Value, string? Feature, ReadOnlyMemory<byte> Bytes,
        TaskCompletionSource<bool>? Done)
    {
        public int Stream, Offset;
        public Guid Offer;
        public CancellationToken Permission;
    }

    private readonly Channel<Write> _out = Channel.CreateBounded<Write>(new BoundedChannelOptions(256) { SingleReader = true });
    private readonly SemaphoreSlim[] _sending = LinkFeatures.Names.Select(_ => new SemaphoreSlim(1, 1)).ToArray();
    private readonly SemaphoreSlim[] _credits = LinkFeatures.Names.Select(_ => new SemaphoreSlim(1, 1)).ToArray();
    private readonly ConcurrentDictionary<int, int> _unacknowledged = new();
    private readonly CancellationTokenSource _closed = new();
    public LinkWire Wire { get; } = wire;
    public LinkTrust Trust { get; } = trust;
    public bool Preferred { get; } = preferred;
    public bool Credits { get; } = credits;
    public int RemotePort { get; init; }
    public bool Ready { get; set; }
    public bool CheckingNetwork { get; set; }
    public int RemoteAllowed { get; set; }
    public volatile int Open;
    private readonly Typing.TypingEndState _typingEnd = new();

    // Called while the hub gate keeps the session and its grant current.
    public void RememberTyping(Typing.TypingMessage message) => _typingEnd.Remember(message);

    public void EndTyping()
    {
        var run = _typingEnd.Take();
        if (run != Guid.Empty)
            _out.Writer.TryWrite(new(LinkKind.TypingEnd, 0, null, default, null) { Offer = run });
    }
    public Guid RemoteOffer { get; set; }
    private readonly CancellationTokenSource?[] _permissions = new CancellationTokenSource?[LinkFeatures.Names.Length];
    public CancellationToken Permission(int index) => _permissions[index]!.Token;
    public CancellationToken PermissionIfOpen(int index) => _permissions[index]?.Token ?? default;

    public void SetPermission(int index, bool open)
    {
        if (open) _permissions[index] = new();
        else
        {
            _permissions[index]?.Cancel();
            _permissions[index]?.Dispose();
            _permissions[index] = null;
        }
    }
    public int[] Epochs { get; } = new int[LinkFeatures.Names.Length];

    public SemaphoreSlim Sending(int index) => _sending[index];
    public bool Permissions(int allowed, Guid offer)
        => _out.Writer.TryWrite(new(LinkKind.Permissions, allowed, null, default, null) { Offer = offer });
    public bool FileCallback(Guid token)
        => _out.Writer.TryWrite(new(LinkKind.FileCallback, 0, null, default, null) { Offer = token });
    public bool Pong(int nonce) => _out.Writer.TryWrite(new(LinkKind.Pong, nonce, null, default, null));
    public bool TryInput(ReadOnlyMemory<byte> bytes, CancellationToken permission)
        => _out.Writer.TryWrite(new(LinkKind.UrgentInput, 0, null, bytes, null) { Permission = permission });

    private double _inputBudget = 256;
    private long? _lastInput;
    public bool TakeInputBudget(TimeProvider clock)
    {
        var now = clock.GetTimestamp();
        if (_lastInput is { } last)
            _inputBudget = Math.Min(256, _inputBudget + clock.GetElapsedTime(last, now).TotalSeconds * 1500);
        _lastInput = now;
        if (_inputBudget < 1) return false;
        _inputBudget--;
        return true;
    }

    public void ReturnCredit(int stream)
    {
        if (Credits && !_out.Writer.TryWrite(new(LinkKind.Credit, stream, null, default, null))) Close();
    }

    public async Task<bool> WaitForCreditAsync(int index, CancellationToken permission)
    {
        if (!Credits) return true;
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token, permission);
        try { await _credits[index].WaitAsync(wait.Token).ConfigureAwait(false); return true; }
        catch (OperationCanceledException) { return false; }
    }

    public void ReleaseCredit(int index)
    {
        if (Credits) _credits[index].Release();
    }

    public void OnCredit(int stream)
    {
        if (_unacknowledged.TryRemove(stream, out var index)) ReleaseCredit(index);
    }

    private readonly object _probeGate = new();
    private (int Nonce, TaskCompletionSource<bool> Done)? _probe;
    private static int _nonce;

    public async Task<bool> IsAliveAsync(CancellationToken ct, int seconds = 2)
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
        try { return await reply.WaitAsync(TimeSpan.FromSeconds(seconds), ct); }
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

    public Task<bool> SendAsync(string feature, ReadOnlyMemory<byte> bytes, CancellationToken permission) => Queue(LinkKind.Data, feature, bytes, permission);
    public Task<bool> RevokeAsync() => Queue(LinkKind.Unpair, null, default);

    private Task<bool> Queue(LinkKind kind, string? feature, ReadOnlyMemory<byte> bytes, CancellationToken permission = default)
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (_out.Writer.TryWrite(new(kind, 0, feature, bytes, done) { Permission = permission })) return done.Task;
        if (feature != null) ReleaseCredit(Array.IndexOf(LinkFeatures.Names, feature));
        return Task.FromResult(false);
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
                    if (entry.Permission.IsCancellationRequested) continue;
                    var sent = false;
                    try
                    {
                        using var timeout = Timeout(ct);
                        if (entry.Kind == LinkKind.Permissions)
                            await Wire.WritePermissionsAsync(entry.Value, timeout.Token, entry.Offer);
                        else if (entry.Kind == LinkKind.UrgentInput)
                            await Wire.WriteInputAsync(entry.Bytes, timeout.Token);
                        else if (entry.Kind == LinkKind.FileCallback) await Wire.WriteFileCallbackAsync(entry.Offer, timeout.Token);
                        else if (entry.Kind == LinkKind.TypingEnd) await Wire.WriteTypingEndAsync(entry.Offer, timeout.Token);
                        else await Wire.WriteControlAsync(entry.Kind, entry.Value, timeout.Token);
                        sent = true;
                    }
                    finally { entry.Done?.TrySetResult(sent); }
                }
                if (!pending.TryPeek(out var write)) continue;
                using var deadline = Timeout(ct);
                if (write.Permission.IsCancellationRequested)
                {
                    if (write.Stream != 0)
                        await Wire.WriteControlAsync(LinkKind.Abort, write.Stream, deadline.Token);
                    else ReleaseCredit(Array.IndexOf(LinkFeatures.Names, write.Feature));
                    pending.Dequeue();
                    write.Done?.TrySetResult(false);
                    continue;
                }
                if (write.Stream == 0)
                {
                    write.Stream = ++nextStream;
                    if (write.Stream == 0) write.Stream = ++nextStream;
                    if (Credits) _unacknowledged[write.Stream] = Array.IndexOf(LinkFeatures.Names, write.Feature);
                    await Wire.BeginDataAsync(write.Feature!, write.Bytes.Length, deadline.Token, write.Stream);
                }
                else
                {
                    var size = Math.Min(Wire.BulkChunkSize((Open & LinkFeatures.Bit("input")) != 0), write.Bytes.Length - write.Offset);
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
        _closed.Cancel();
        lock (_probeGate) _probe?.Done.TrySetResult(false);
        Wire.Dispose();
    }
}
