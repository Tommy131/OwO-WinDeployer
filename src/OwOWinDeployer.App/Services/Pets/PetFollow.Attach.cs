using System.Windows;
using System.Windows.Threading;
using System.Windows.Interop;
using Microsoft.Win32;
using OwOWinDeployer.App.Services.Link;
using OwOWinDeployer.App.Views.Pet;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Services.Pets;

public sealed partial class PetFollow
{
    private static DeviceHub? _hub;
    private static Action<Func<PetSide>?, Func<bool>?, IPetCarry?>? _configureInput;

    /// <summary>Call on the UI thread. An already open pet channel is picked up immediately.</summary>
    public static void Attach(DeviceHub hub)
        => Attach(hub, null, null, null);

    internal static void Attach(DeviceHub hub, Func<PetSide>? peerSide, Func<bool>? keysGoToPeer, IPetCarry? carry)
    {
        if (ReferenceEquals(_hub, hub))
        {
            Application.Current.Dispatcher.VerifyAccess();
            _configureInput?.Invoke(peerSide, keysGoToPeer, carry);
            return;
        }
        var app = Application.Current;
        app.Dispatcher.VerifyAccess();
        if (_hub != null) throw new InvalidOperationException("Pet follow already has a device hub.");

        var care = PetCare.Shared;
        var settings = SettingsStore.Load();
        var locked = false;
        SessionSwitchEventHandler sessionSwitch = (_, e) =>
        {
            if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.SessionUnlock)
            {
                Volatile.Write(ref locked, e.Reason == SessionSwitchReason.SessionLock);
                app.Dispatcher.BeginInvoke(() => { if (locked) care.StopCrossing(); });
            }
        };
        SystemEvents.SessionSwitch += sessionSwitch;
        var follow = new PetFollow(new HubLink(hub, app.Dispatcher), care, () => settings.KeyWidgetPet, selected =>
        {
            settings.KeyWidgetPet = selected;
            if (DataFile.Write(SettingsStore.FilePath, settings, new() { WriteIndented = true }))
                care.AcknowledgeKeyWidgetPet(selected);
        }, ReadPresence, post: action => app.Dispatcher.BeginInvoke(action, DispatcherPriority.Background),
            choicePreview: () => PetChoicePreview.For(care, PetLibrary.Get(settings.KeyWidgetPet), DateOnly.FromDateTime(DateTime.Now)));
        var knownDesigns = OwnDesigns();
        void DesignsChanged()
        {
            var current = OwnDesigns();
            if (care.CanCare)
            {
                var edited = knownDesigns.Keys.Union(current.Keys)
                    .Where(id => knownDesigns.GetValueOrDefault(id) != current.GetValueOrDefault(id)).ToArray();
                foreach (var id in edited) care.RememberEdit("design:" + id);
                if (edited.Length != 0) care.Keep(DateTime.UtcNow);
            }
            knownDesigns = current;
            follow.DesignsChanged();
        }
        void ReadCopiedDesigns() => knownDesigns = OwnDesigns();
        static Dictionary<string, string> OwnDesigns() => PetLibrary.Pets.Where(p => !p.IsBuiltIn)
            .ToDictionary(p => p.Design.Id, p => p.Design.Source);
        KeyWidgetWindow? Widget() => app.Windows.OfType<KeyWidgetWindow>().FirstOrDefault(w => w.IsVisible);
        _configureInput = (side, routed, input) =>
        {
            if (side != null) follow.PeerSide = side;
            if (routed != null) follow.KeysGoToPeer = routed;
            if (input != null && !ReferenceEquals(follow._carry, input))
                BindCarry(follow, settings, input, Widget);
        };
        _configureInput(peerSide, keysGoToPeer, carry);
        follow.EnableSurvey();
        follow.UseHabits(settings, () => SettingsStore.Save(settings));
        PetPresence ReadPresence()
        {
            var widget = Widget();
            return new(UserPresence.MayDisturb, UserPresence.Idle, Volatile.Read(ref locked), Bedtime.IsNow,
                widget?.CanReceivePet == true, widget?.TravelState ?? PetTravelState.Awake);
        }
        var keyboard = KeyboardMonitor.Widget;
        bool Consent() => settings.KeyWidgetNoticeAccepted && settings.KeyWidgetListenKeys;
        follow.KeyboardConsent = Consent;
        follow.KeySensing = () => Consent() && !Volatile.Read(ref locked) && keyboard.IsRunning && Widget()?.IsPaused != true;
        void Sense()
        {
            var widget = Widget();
            if (widget == null)
            {
                keyboard.IncludeLabels = false;
                if (Consent() && !Volatile.Read(ref locked) && follow._peer != null) keyboard.Start();
                else keyboard.Stop();
            }
            follow.ListenForTyping(follow.KeySensing());
        }
        void Pressed(bool text)
        {
            follow.ListenForTyping(follow.KeySensing());
            follow.CountKey(text);
        }
        keyboard.KeyDown += Pressed;
        care.AnimateFollow = () => ReadPresence().Animate;
        void Prompt() => app.Dispatcher.BeginInvoke(() =>
        {
            var main = app.MainWindow;
            var dialogOpen = ComponentDispatcher.IsThreadModal || app.Windows.OfType<Window>()
                .Any(w => w != main && w.IsVisible && (w.Owner != null || w.ShowActivated));
            if (!follow.ClaimChoicePrompt(main is { IsActive: true }, UserPresence.MayDisturb, dialogOpen)) return;
            var pet = PetLibrary.Get(settings.KeyWidgetPet);
            PetFollowText.Choose(follow, care.DisplayName(pet));
        }, DispatcherPriority.Background);
        void Activated(object? sender, EventArgs e) => Prompt();
        care.HomeChanged += Prompt;
        PetLibrary.Changed += DesignsChanged;
        care.SyncCopyChanged += ReadCopiedDesigns;
        care.BundleReplaced += ReadCopiedDesigns;
        app.Activated += Activated;
        Window? observed = null;
        void ObserveWindow()
        {
            if (ReferenceEquals(observed, app.MainWindow)) return;
            if (observed != null) observed.Activated -= Activated;
            observed = app.MainWindow;
            if (observed != null) observed.Activated += Activated;
            Prompt();
        }
        const string noticeTag = "pet-offline";
        var toastVisible = false;
        void ShowOfflineNotice()
        {
            var canUseWidget = ReadPresence().Visible && !settings.KeyWidgetClickThrough;
            if (toastVisible && (!follow.OfflineNotice || canUseWidget))
            {
                ToastService.Dismiss(noticeTag);
                toastVisible = false;
            }
            if (canUseWidget || !follow.ClaimOfflineNotice()) return;
            toastVisible = ToastService.TryShow(Localizer.T("pets.title"), PetFollowText.Status(follow),
                clicked: () => app.Dispatcher.BeginInvoke(() => PetFollowText.Recover(follow)),
                action: Localizer.T("pets.follow.recover"), tag: noticeTag);
        }
        _hub = hub;
        var timer = new DispatcherTimer(DispatcherPriority.Background, app.Dispatcher) { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            ObserveWindow();
            Sense();
            follow.Poll();
            ShowOfflineNotice();
            // Some dialogs return focus without another activation event.
            if (follow.ChoicePromptPending && app.MainWindow is { IsActive: true }) Prompt();
        };
        ObserveWindow();
        timer.Start();
        app.Exit += (_, _) =>
        {
            timer.Stop();
            _configureInput = null;
            follow.StopMoves();
            keyboard.KeyDown -= Pressed;
            keyboard.Stop();
            if (toastVisible) ToastService.Dismiss(noticeTag);
            if (observed != null) observed.Activated -= Activated;
            app.Activated -= Activated;
            care.HomeChanged -= Prompt;
            PetLibrary.Changed -= DesignsChanged;
            care.SyncCopyChanged -= ReadCopiedDesigns;
            care.BundleReplaced -= ReadCopiedDesigns;
            SystemEvents.SessionSwitch -= sessionSwitch;
        };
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
        public bool IsPaired(string id) => Device(id) != null;
        public bool IsOffline(string id) => _hub.Port > 0 && Device(id) is { Online: false } device && device.Allowed.Contains(Feature);
        public bool IsOpen(string id) => Device(id)?.Active.Contains(Feature) == true;
        public PetPeer? PairedPeer => _hub.Devices.FirstOrDefault() is { } peer ? Peer(peer) : null;
        public PetPeerAccess Access(string id)
        {
            if (Device(id) is not { Online: true } peer) return PetPeerAccess.Offline;
            if (!peer.Allowed.Contains(Feature)) return PetPeerAccess.LocalDisabled;
            if (!peer.RemoteAllowed.Contains(Feature)) return PetPeerAccess.RemoteDisabled;
            return peer.Active.Contains(Feature) ? PetPeerAccess.Open : PetPeerAccess.Offline;
        }
        public PetPeer? OpenPeer => _hub.Devices.FirstOrDefault(d => d.Active.Contains(Feature)) is { } peer ? Peer(peer) : null;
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
