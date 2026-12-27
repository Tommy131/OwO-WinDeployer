using System.Threading.Channels;

namespace OwOWinDeployer.App.Services.Link;

internal sealed class LinkSession(LinkWire wire, LinkTrust trust, bool preferred)
{
    private sealed record Write(LinkKind Kind, int Value, string? Feature, ReadOnlyMemory<byte> Bytes,
        TaskCompletionSource<bool>? Done);

    private readonly Channel<Write> _out = Channel.CreateBounded<Write>(new BoundedChannelOptions(16) { SingleReader = true });
    public LinkWire Wire { get; } = wire;
    public LinkTrust Trust { get; } = trust;
    public bool Preferred { get; } = preferred;
    public SemaphoreSlim Sending { get; } = new(1, 1);
    public int RemoteAllowed { get; set; }
    public int Open { get; set; }
    public int[] Epochs { get; } = new int[LinkFeatures.Names.Length];

    public bool Permissions(int allowed) => _out.Writer.TryWrite(new(LinkKind.Permissions, allowed, null, default, null));

    public Task<bool> SendAsync(string feature, ReadOnlyMemory<byte> bytes)
        => Queue(LinkKind.Data, feature, bytes);

    public Task<bool> RevokeAsync() => Queue(LinkKind.Unpair, null, default);

    private Task<bool> Queue(LinkKind kind, string? feature, ReadOnlyMemory<byte> bytes)
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        return _out.Writer.TryWrite(new(kind, 0, feature, bytes, done)) ? done.Task : Task.FromResult(false);
    }

    public async Task WriteAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var write in _out.Reader.ReadAllAsync(ct))
            {
                var sent = false;
                try
                {
                    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    deadline.CancelAfter(LinkWire.TransferTimeout);
                    if (write.Feature != null) await Wire.WriteDataAsync(write.Feature, write.Bytes, deadline.Token);
                    else if (write.Kind == LinkKind.Permissions) await Wire.WritePermissionsAsync(write.Value, deadline.Token);
                    else await Wire.WriteUnpairAsync(deadline.Token);
                    sent = true;
                }
                finally { write.Done?.TrySetResult(sent); }
            }
        }
        catch (Exception ex) when (LinkWire.IsLinkError(ex)) { }
        finally
        {
            Close();
            while (_out.Reader.TryRead(out var write)) write.Done?.TrySetResult(false);
        }
    }

    public void Close()
    {
        if (_out.Writer.TryComplete()) Wire.Dispose();
    }
}
