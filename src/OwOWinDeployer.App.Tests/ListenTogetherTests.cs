using OwOWinDeployer.App.Services.Audio;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public class ListenTogetherTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void TwoInstances_RenderTheSameBeatWithin60Ms(int delayPattern)
    {
        var random = new Random(42);
        using var rig = new Rig
        {
            Playing = true,
            Delay = (from, message) => delayPattern switch
            {
                0 => random.Next(151) / 1000.0,
                1 => message.Kind switch
                {
                    BeatMessageKind.Ping => (int)(message.SentAt * 2) % 4 < 2 ? 0 : 0.15,
                    BeatMessageKind.Pong => (int)(message.PingSentAt * 2) % 4 < 2 ? 0.15 : 0,
                    _ => random.Next(151) / 1000.0,
                },
                _ => 0.15,
            },
        };
        rig.AllowBoth();
        var senderFlow = new MusicFlow();
        var petFlow = new MusicFlow();
        var rendered = 0;
        var maxError = 0.0;
        rig.Advance(30, () =>
        {
            var local = rig.Sender.Playback(rig.NowA, rig.LocalGroove, null, true);
            var remote = rig.PetPlayback();
            var sender = Render(senderFlow, rig.NowA, local);
            var pet = Render(petFlow, rig.NowB, remote);
            if (rig.NowA - Rig.Start < 3) return;
            Assert.True(remote.Remote);
            Assert.Equal(MusicPhase.Dancing, pet.Phase);
            maxError = Math.Max(maxError, Math.Abs(sender.Beats - pet.Beats) * 60 / Rig.Bpm);
            rendered++;
        });
        Assert.True(rendered > 1000);
        Assert.InRange(maxError, 0, 0.060);
    }

    [Fact]
    public void ThePetNamesTheSongButCutsALongOne()
    {
        MusicPlayback Song(string title) => new(null, null, true, Remote: true, Title: new(title, "Band"), PeerName: "Laptop");
        Assert.Contains("Morning Rain", Song("Morning Rain").Spoken);
        Assert.DoesNotContain("Band", Song("Morning Rain").Spoken);
        Assert.Contains(new string('a', 40), Song(new string('a', 40)).Spoken);
        Assert.Contains(new string('歌', 39) + "…", Song(new string('歌', 200)).Spoken);
        Assert.Contains("Laptop", (Song("x") with { Title = null }).Spoken);
        Assert.Null((Song("x") with { Remote = false }).Spoken);
    }

    [Fact]
    public void TitlesFollowListeningConsentAndChangesEvenWithLocalListeningOff()
    {
        var ear = new MusicEar(new ManualTimers());
        ear.SetPetListening(canDance: false, localSound: false);
        using var rig = new Rig(ear) { Playing = true, Title = new("First", "Artist") };
        rig.Allow(true, false);
        rig.Advance(1);
        Assert.Empty(rig.Titles);
        rig.AllowBoth();
        rig.Advance(1);
        Assert.Empty(rig.Titles);

        ear.SetPetListening(canDance: true, localSound: false);
        rig.Advance(1);
        Assert.False(ear.IsOn);
        Assert.Equal(rig.Title, Assert.Single(rig.Titles));
        Assert.Equal(rig.Title, rig.PetPlayback().Title);
        Assert.Null(rig.PetPlayback().LocalGroove);
        Assert.Contains("Laptop", rig.PetPlayback().RemoteText);
        Assert.Contains("First", rig.PetPlayback().RemoteText);
        rig.Advance(10);
        Assert.Single(rig.Titles);

        rig.Title = new("Second", "");
        rig.Advance(1);
        Assert.Equal(2, rig.Titles.Count);
        Assert.Equal(rig.Title, rig.PetPlayback().Title);
        Assert.Null(rig.PetPlayback(rig.LocalGroove).RemoteText);

        rig.Title = null;
        rig.Advance(1);
        Assert.Null(rig.Titles.Last());
        Assert.Null(rig.PetPlayback().Title);
        Assert.Contains("Laptop", rig.PetPlayback().RemoteText);

        ear.SetPetListening(canDance: false, localSound: false);
        rig.Advance(1);   // The goodbye needs a moment to arrive.
        rig.Title = new("Third", "");
        rig.Advance(2);
        Assert.Equal(3, rig.Titles.Count);
        ear.SetPetListening(canDance: true, localSound: false);
        rig.Advance(1);
        Assert.Equal(rig.Title, rig.Titles.Last());
        Assert.Equal(4, rig.Titles.Count);
    }

    [Theory]
    [InlineData("stop")]
    [InlineData("timeout")]
    [InlineData("disconnect")]
    public void TitlesAreForgottenBeforeTheNextBeat(string interruption)
    {
        using var rig = new Rig { Playing = true, Title = new("Previous song", "") };
        rig.AllowBoth();
        rig.Advance(1);
        Assert.NotNull(rig.PetPlayback().Title);

        if (interruption == "disconnect") rig.Allow(false, true);
        else if (interruption == "stop") rig.Playing = false;
        else rig.BlockSender = true;

        // Bypass the sender on recovery to check that no cached title is attached to a fresh beat.
        rig.Advance(interruption == "timeout" ? 3.1 : 0.3);
        Assert.Null(rig.PetPlayback().RemoteText);
        if (interruption == "disconnect")
        {
            rig.Title = null;
            rig.AllowBoth();
            rig.Advance(1);
        }
        else
        {
            rig.BlockSender = true;
            rig.B.Inject(BeatMessage.Beat(rig.NowA, rig.LocalGroove));
        }
        Assert.True(rig.PetPlayback().Remote);
        Assert.Null(rig.PetPlayback().Title);
    }

    [Fact]
    public void ResumedBeatsGetTheCurrentTitleAfterTimeout()
    {
        using var rig = new Rig { Playing = true, Title = new("Song", "") };
        rig.AllowBoth();
        rig.Advance(1);
        Assert.Equal(rig.Title, Assert.Single(rig.Titles));
        rig.BlockSender = true;
        rig.Advance(3.2);
        Assert.Null(rig.PetPlayback().Title);
        rig.BlockSender = false;
        rig.Advance(2);
        Assert.Equal(rig.Title, rig.PetPlayback().Title);
    }

    [Fact]
    public void MalformedTitleMessagesLeaveCurrentPlaybackIntact()
    {
        using var rig = new Rig { Playing = true, Title = new("Valid title", "") };
        rig.AllowBoth();
        rig.Advance(1);
        rig.B.Deliver([1, 7, 1, 0, 255]);
        rig.B.Deliver([2, 7, 0, 0]);
        var oversized = new byte[513];
        oversized[0] = 1;
        oversized[1] = 7;
        rig.B.Deliver(oversized);
        Assert.True(rig.PetPlayback().Remote);
        Assert.Equal(rig.Title, rig.PetPlayback().Title);
    }

    [Fact]
    public void TitleCodecBoundsUtf8AndRejectsBrokenPackets()
    {
        Assert.Null(MusicTitle.Clean("\u0000\u202e", "Artist"));
        var title = MusicTitle.Clean("\u0000" + string.Concat(Enumerable.Repeat("\U0001f3b5", 200)), "Artist");
        var bytes = MusicTitle.Encode(title);
        Assert.Equal(512, bytes.Length);
        Assert.True(MusicTitle.TryParse(bytes, out var decoded));
        Assert.Equal(title, decoded);
        Assert.Equal(127, decoded!.Title.Length / 2);
        Assert.Equal("", decoded.Artist);
        Assert.Equal(new MusicTitle("ab", "cd"), MusicTitle.Clean("a\u202eb", "c\nd"));

        Assert.False(MusicTitle.TryParse(new byte[513], out _));
        Assert.False(MusicTitle.TryParse([2, 7, 0, 0], out _));
        Assert.False(MusicTitle.TryParse([1, 7, 3, 0, 97], out _));
        Assert.False(MusicTitle.TryParse([1, 7, 1, 0, 255], out _));
        Assert.False(MusicTitle.TryParse([1, 7, 0, 0, 97], out _));
        Assert.Null(BeatMessage.Parse(bytes));
    }

    [Fact]
    public void MutualConsentStartsAHeadlessEar_AndIdleSendsNothing()
    {
        using var rig = new Rig { Playing = true };
        rig.Advance(5);
        rig.Allow(true, false);
        rig.Advance(5);
        Assert.Equal(0, rig.SourceReads);
        Assert.Empty(rig.Sent);
        Assert.False(rig.PetPlayback().Remote);

        rig.AllowBoth();
        rig.Advance(1);
        Assert.True(rig.SenderListening);
        Assert.True(rig.PetPlayback().Remote);
        rig.Playing = false;
        rig.Advance(1);
        Assert.Contains(rig.Sent, x => x.Message.Kind == BeatMessageKind.Stop);
        Assert.Null(rig.PetPlayback().Groove);
        var packets = rig.Sent.Count(x => x.From == 0);
        rig.Advance(120);
        Assert.Equal(packets, rig.Sent.Count(x => x.From == 0));
        rig.Allow(false, true);
        Assert.False(rig.SenderListening);
        var samples = rig.SourceReads;
        rig.Advance(5);
        Assert.Equal(samples, rig.SourceReads);
    }

    [Fact]
    public void LocalMusicWins_RemoteHasNoLocalPlayerOrTaughtState_AndLossFadesTheDance()
    {
        using var rig = new Rig { Playing = true };
        var player = new PlayerSignal(PlayerState.Paused, 17, 3, 5);
        var local = new Groove(42, 83, 0.9, MusicMood.Sad, IsTaught: true);
        rig.AllowBoth();
        rig.Advance(1);

        var remote = rig.PetPlayback(player: player);
        Assert.True(remote.Remote);
        Assert.Null(remote.Player);
        Assert.False(remote.Groove!.Value.IsTaught);
        var chosen = rig.PetPlayback(local, player);
        Assert.False(chosen.Remote);
        Assert.Equal((local, player), (chosen.Groove!.Value, chosen.Player!.Value));

        var flow = new MusicFlow();
        rig.Advance(2, () => Render(flow, rig.NowB, rig.PetPlayback()));
        rig.BlockSender = true;
        var lastBeat = rig.Sent.Last(x => x.From == 0 && x.Message.Kind == BeatMessageKind.Beat).At;
        rig.Advance(lastBeat + 2.98 - rig.NowA);
        Assert.True(rig.PetPlayback().Remote);
        rig.Advance(0.04);
        Assert.Null(rig.PetPlayback().Groove);
        rig.Advance(2, () => Render(flow, rig.NowB, rig.PetPlayback()));
        Assert.Equal(0, Render(flow, rig.NowB, rig.PetPlayback()).Amplitude);

        rig.Allow(false, false);
        rig.BlockSender = false;
        rig.AllowBoth();
        rig.Advance(1);
        Assert.True(rig.PetPlayback().Remote);
        rig.Allow(true, false);
        Assert.Null(rig.PetPlayback().Groove);
        Assert.Equal(new MusicPlayback(local, player, true), rig.PetPlayback(local, player, sounds: true));
    }

    [Fact]
    public void UnsolicitedClockRepliesFutureStopsAndFloodsDoNotControlPlayback()
    {
        using var rig = new Rig { Playing = true };
        rig.AllowBoth();
        rig.Advance(2);
        Assert.True(rig.PetPlayback().Remote);
        rig.B.Inject(BeatMessage.Pong(1, 2, 2.01));
        rig.B.Inject(BeatMessage.Stop(rig.NowA + 30));
        rig.B.Inject(BeatMessage.Beat(rig.NowA - 20, new Groove(900, 120, 1, MusicMood.Sad)));
        for (var i = 0; i < 10_000; i++) rig.B.Inject(BeatMessage.Ping(rig.NowA));
        rig.Advance(0.1);
        Assert.InRange(rig.Sent.Count(x => x.From == 1 && x.Message.Kind == BeatMessageKind.Pong), 0, 1);
        var heard = rig.PetPlayback().Groove!.Value;
        Assert.Equal(MusicMood.Happy, heard.Mood);
        Assert.InRange(Math.Abs(heard.Beats - rig.LocalGroove.Beats) * 60 / Rig.Bpm, 0, 0.060);

        rig.Allow(false, false);
        rig.B.Inject(BeatMessage.Beat(rig.NowA, rig.LocalGroove));
        Assert.Null(rig.PetPlayback().Groove);
    }

    [Fact]
    public void ABlockedSendDoesNotQueueBeatHistory()
    {
        using var rig = new Rig { Playing = true };
        rig.A.BlockedWrite = new();
        rig.AllowBoth();
        rig.Advance(15);
        Assert.Single(rig.Sent, x => x.From == 0);
        rig.A.BlockedWrite.SetResult(false);
        rig.A.BlockedWrite = null;
        rig.Advance(1);
        Assert.True(rig.PetPlayback().Remote);
        Assert.All(rig.Sent.Where(x => x.From == 0 && x.Message.Kind == BeatMessageKind.Beat),
            x => Assert.Equal((x.At - Rig.Start) * Rig.Bpm / 60, x.Message.Groove.Beats, 6));
    }

    [Fact]
    public void LocalMusicOffStillDancesToRemoteBeatsWithoutOpeningLocalCapture()
    {
        var time = new ManualTimers();
        var ear = new MusicEar(time);
        var availabilityChanges = 0;
        ear.DanceAvailabilityChanged += () => availabilityChanges++;
        using var rig = new Rig(ear) { Playing = true };
        var flow = new MusicFlow();
        var scene = default(MusicScene);
        ear.SetPetListening(canDance: true, localSound: false);
        rig.AllowBoth();
        rig.Advance(3, () => scene = Render(flow, rig.NowB, rig.PetPlayback()));

        Assert.False(ear.IsOn);
        Assert.True(rig.Pet.CanReceive);
        Assert.True(rig.SenderListening);
        Assert.True(rig.PetPlayback().Remote);
        Assert.Equal(MusicPhase.Dancing, scene.Phase);
        Assert.Null(ear.Song);
        Assert.Equal(0, time.Created);

        ear.SetPetListening(canDance: false, localSound: false);
        rig.Advance(1);
        Assert.False(rig.Pet.CanReceive);
        Assert.False(rig.PetPlayback().Remote);
        Assert.False(rig.SenderListening);
        Assert.Equal(2, availabilityChanges);
        Assert.Equal(0, time.Created);
    }

    [Fact]
    public void OpenChannelWaitsForListeningAndStopsOnWithdrawalOrLostRenewals()
    {
        using var rig = new Rig { Playing = true, WantsMusic = false };
        rig.AllowBoth();
        rig.Advance(12);
        Assert.False(rig.SenderListening);
        Assert.Equal(0, rig.SourceReads);
        Assert.Empty(rig.Sent);

        rig.WantsMusic = true;
        rig.Advance(1);
        Assert.True(rig.SenderListening);
        Assert.True(rig.PetPlayback().Remote);
        rig.WantsMusic = false;
        rig.Advance(0.25);
        Assert.Contains(rig.Sent, x => x.Message.Kind == BeatMessageKind.NotListening);
        Assert.False(rig.SenderListening);
        Assert.False(rig.PetPlayback().Remote);

        rig.WantsMusic = true;
        rig.Advance(20);
        Assert.True(rig.SenderListening);
        rig.BlockPet = true;
        rig.Advance(11);
        Assert.False(rig.SenderListening);
        var reads = rig.SourceReads;
        rig.Advance(1);
        Assert.Equal(reads, rig.SourceReads);
    }

    [Fact]
    public void EarExpiresSharingWithoutDispatcherPolling()
    {
        var time = new ManualTimers();
        var ear = new MusicEar(time);
        ear.Share(true, TimeSpan.FromSeconds(10));
        time.Now = 11 * time.TimestampFrequency;
        time.Fire();
        Assert.True(time.Timer.Disposed);
    }

    [Fact]
    public void EarKeepsOneWorkerUntilBothConsumersReleaseIt()
    {
        var time = new ManualTimers();
        var ear = new MusicEar(time);
        ear.Share(true);
        Assert.False(ear.IsOn);
        Assert.Null(ear.Now);
        Assert.Null(ear.Song);
        ear.SetPetListening(canDance: true, localSound: true);
        ear.Share(false);
        Assert.True(ear.IsOn);
        ear.Share(true);
        ear.SetPetListening(canDance: false, localSound: true);
        Assert.False(ear.IsOn);
        Assert.Equal(1, time.Created);
        Assert.Equal(1, time.Timer.Changes);

        ear.Share(false);
        Assert.Equal(2, time.Timer.Changes);
        // Fire only the shutdown callback. It has no reason to open any real audio device.
        time.Fire();
        Assert.True(time.Timer.Disposed);
        ear.Share(true);
        Assert.Equal(2, time.Created);
        ear.Share(false);
        time.Fire();
    }

    private static MusicScene Render(MusicFlow flow, double now, MusicPlayback music)
        => flow.Step(now, music.Groove, music.Player, music.Sounds, music.FollowBeat);

    private sealed class ManualTimers : TimeProvider
    {
        private TimerCallback? _callback;
        public int Created;
        public long Now;
        public override long GetTimestamp() => Now;
        public ManualTimer Timer = new();

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            _callback = callback;
            Created++;
            return Timer = new ManualTimer();
        }

        public void Fire() => _callback!(null);

        public sealed class ManualTimer : ITimer
        {
            public int Changes;
            public bool Disposed;
            public bool Change(TimeSpan dueTime, TimeSpan period) { Changes++; return true; }
            public void Dispose() => Disposed = true;
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }

    private sealed class Rig : IDisposable
    {
        public const double Start = 20, Bpm = 120;
        private const double Offset = 1234.5;
        private readonly PriorityQueue<(int To, byte[] Bytes), (double Due, int Index)> _wire = new();
        private readonly double[] _lastArrival = new double[2];
        private bool _open;
        private int _packets;
        public double NowA { get; private set; } = Start;
        public double NowB => NowA + Offset;
        public bool Playing, BlockSender, BlockPet;
        public MusicTitle? Title;
        public readonly List<MusicTitle?> Titles = [];
        public bool WantsMusic = true;
        public bool SenderListening { get; private set; }
        public int SourceReads { get; private set; }
        public Func<int, BeatMessage, double> Delay { get; init; } = (_, _) => 0;
        public readonly List<(int From, double At, BeatMessage Message)> Sent = new();
        public readonly TestLink A, B;
        public readonly ListenTogether Sender, Pet;

        private readonly MusicEar? _ear;

        public Rig(MusicEar? ear = null)
        {
            _ear = ear;
            A = new TestLink(bytes => Send(0, bytes));
            B = new TestLink(bytes => Send(1, bytes));
            Sender = new ListenTogether(A, () => NowA, _ => { SourceReads++; return Playing ? LocalGroove : null; }, on => SenderListening = on, () => false, () => Title);
            Pet = new ListenTogether(B, () => NowB, now => ear?.ForSharing(now),
                on => ear?.Share(on, TimeSpan.FromSeconds(ListenTogether.ListeningLifetime)),
                () => ear?.CanDance ?? WantsMusic, peerName: _ => "Laptop");
        }

        public Groove LocalGroove => new((NowA - Start) * Bpm / 60, Bpm, 0.6, MusicMood.Happy);
        public MusicPlayback PetPlayback(Groove? local = null, PlayerSignal? player = null, bool sounds = false)
            => Pet.Playback(NowB, local ?? _ear?.LocalAt(NowB), player ?? _ear?.Player, sounds || _ear?.IsSounding == true);

        public void AllowBoth() => Allow(true, true);

        public void Allow(bool a, bool b)
        {
            var open = a && b;
            if (open == _open) return;
            _open = open;
            if (!open) { _wire.Clear(); Array.Clear(_lastArrival); }
            A.SetOpen(open);
            B.SetOpen(open);
        }

        private Task<bool> Send(int from, byte[] bytes)
        {
            Assert.True(_open);
            var message = BeatMessage.Parse(bytes);
            if (message != null) Sent.Add((from, NowA, message));
            else
            {
                Assert.True(MusicTitle.TryParse(bytes, out var title));
                Titles.Add(title);
            }
            var endpoint = from == 0 ? A : B;
            if (endpoint.BlockedWrite is { } blocked) return blocked.Task;
            if (!(from == 0 ? BlockSender : BlockPet))
            {
                var to = 1 - from;
                var due = Math.Max(_lastArrival[to], NowA + (message == null ? 0 : Delay(from, message)));
                _lastArrival[to] = due;
                _wire.Enqueue((to, bytes), (due, ++_packets));
            }
            return Task.FromResult(true);
        }

        public void Advance(double duration, Action? frame = null)
        {
            var end = NowA + duration;
            while (NowA < end)
            {
                var tick = Math.Min(end, NowA + 0.02);
                DeliverBefore(tick);
                NowA = tick;
                Sender.Poll();
                Pet.Poll();
                DeliverBefore(tick);
                frame?.Invoke();
            }
        }

        private void DeliverBefore(double tick)
        {
            while (_wire.TryPeek(out _, out var next) && next.Due <= tick)
            {
                var (to, bytes) = _wire.Dequeue();
                NowA = next.Due;
                (to == 0 ? A : B).Deliver(bytes);
            }
        }

        public void Dispose() { Sender.Dispose(); Pet.Dispose(); }
    }

    private sealed class TestLink(Func<byte[], Task<bool>> send) : IMusicLink
    {
        private const string Peer = "other";
        public TaskCompletionSource<bool>? BlockedWrite;
        public event Action<string>? Opened;
        public event Action<string>? Closed;
        public event Action<string, byte[]>? Received;
        public Task<bool> SendAsync(string peer, byte[] bytes) => send(bytes);
        public void SetOpen(bool on) { if (on) Opened?.Invoke(Peer); else Closed?.Invoke(Peer); }
        public void Deliver(byte[] bytes) => Received?.Invoke(Peer, bytes);
        public void Inject(BeatMessage message) => Deliver(message.Encode());
    }
}
