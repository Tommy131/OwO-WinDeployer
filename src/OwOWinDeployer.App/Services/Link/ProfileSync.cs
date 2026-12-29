using System.IO;
using System.Threading.Channels;

namespace OwOWinDeployer.App.Services.Link;

internal sealed class ProfileSync : IDisposable
{
    internal const string Feature = "profile";
    private readonly DeviceHub _hub;
    private readonly ProfileStore _store;
    private readonly Channel<bool> _pending = Channel.CreateBounded<bool>(1);

    internal ProfileSync(DeviceHub hub, ProfileStore store)
    {
        _hub = hub;
        _store = store;
        _hub.Opened += Opened;
        _hub.Received += Received;
        _store.LocallyChanged += RequestSend;
        _ = SendAsync();
    }

    private void Opened(LinkDevice peer, string feature)
    {
        if (feature == Feature) RequestSend();
    }

    private void RequestSend() => _pending.Writer.TryWrite(true);

    private async Task SendAsync()
    {
        await foreach (var _ in _pending.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            if (_hub.Devices.SingleOrDefault() is { } peer && peer.Active.Contains(Feature)
                && _store.Export() is { } snapshot)
                await _hub.SendAsync(peer.Fingerprint, Feature, snapshot).ConfigureAwait(false);
        }
    }

    private void Received(LinkDevice peer, string feature, byte[] bytes)
    {
        if (feature != Feature || !peer.ProfilePermission.CanBeCanceled) return;
        try { _store.TryApply(bytes, peer.ProfilePermission); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AuditLog.Warn($"头像和昵称同步后未能保存：{ex.Message}");
        }
    }

    public void Dispose()
    {
        _hub.Opened -= Opened;
        _hub.Received -= Received;
        _store.LocallyChanged -= RequestSend;
        _pending.Writer.TryComplete();
    }
}
