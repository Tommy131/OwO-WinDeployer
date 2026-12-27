using System.Windows;
using System.Windows.Threading;
using OwOWinDeployer.App.Services.Link;
using OwOWinDeployer.App.Views.Pet;

namespace OwOWinDeployer.App.Services.Pets;

public sealed partial class PetFollow
{
    private static DeviceHub? _hub;

    /// <summary>Call once on the UI thread, before starting the hub or opening the pet widget.</summary>
    public static void Attach(DeviceHub hub)
    {
        if (ReferenceEquals(_hub, hub)) return;
        var app = Application.Current;
        app.Dispatcher.VerifyAccess();
        if (_hub != null) throw new InvalidOperationException("Pet follow already has a device hub.");

        var care = PetCare.Shared;
        var settings = SettingsStore.Load();
        var follow = new PetFollow(new HubLink(hub, app.Dispatcher), care, () => PetLibrary.Get(settings.KeyWidgetPet).Id, selected =>
        {
            settings.KeyWidgetPet = selected;
            if (DataFile.Write(SettingsStore.FilePath, settings, new() { WriteIndented = true }))
                care.AcknowledgeKeyWidgetPet(selected);
        }, () =>
        {
            var widget = app.Windows.OfType<KeyWidgetWindow>().FirstOrDefault();
            return new(UserPresence.MayDisturb && !Bedtime.IsNow && widget?.CanCross == true, UserPresence.Idle);
        });
        _hub = hub;
        var timer = new DispatcherTimer(DispatcherPriority.Background, app.Dispatcher) { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => follow.Poll();
        timer.Start();
        app.Exit += (_, _) => timer.Stop();
    }

    private sealed class HubLink : IPetLink
    {
        private const string Feature = "pets";
        private readonly DeviceHub _hub;
        private int _queued;
        public HubLink(DeviceHub hub, Dispatcher ui)
        {
            _hub = hub;
            // Keep the hub's bounded receive lane occupied until the UI has handled the packet.
            hub.Opened += (peer, feature) => { if (feature == Feature) OnUi(() => Opened?.Invoke(Peer(peer))); };
            hub.Closed += (peer, feature) => { if (feature == Feature) OnUi(() => Closed?.Invoke(Peer(peer))); };
            hub.Received += (peer, feature, bytes) => { if (feature == Feature) OnUi(() => Received?.Invoke(Peer(peer), bytes)); };
            void OnUi(Action action) { if (!ui.HasShutdownStarted) ui.Invoke(action, DispatcherPriority.Background); }
        }

        public string Id => _hub.Fingerprint;
        public string? NameOf(string id) => Device(id)?.Name;
        public bool Online(string id) => Device(id)?.Online == true;
        public bool IsOpen(string id) => Device(id)?.Active.Contains(Feature) == true;
        public event Action<PetPeer>? Opened;
        public event Action<PetPeer>? Closed;
        public event Action<PetPeer, byte[]>? Received;
        public void Send(PetPeer peer, byte[] bytes)
        {
            if (Interlocked.Increment(ref _queued) <= 8) _ = SendAsync(peer, bytes);
            else Interlocked.Decrement(ref _queued);
        }
        private async Task SendAsync(PetPeer peer, byte[] bytes)
        {
            try { await _hub.SendAsync(peer.Id, Feature, bytes).ConfigureAwait(false); }
            finally { Interlocked.Decrement(ref _queued); }
        }
        private LinkDevice? Device(string id) => _hub.Devices.FirstOrDefault(d => d.Fingerprint == id);
        private static PetPeer Peer(LinkDevice peer) => new(peer.Fingerprint, peer.Name);
    }
}
