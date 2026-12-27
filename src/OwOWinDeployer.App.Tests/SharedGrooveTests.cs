using System.Buffers.Binary;
using OwOWinDeployer.App.Services.Audio;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public class SharedGrooveTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void InterestMessagesRequireExactLengthAndValidTime(bool listening)
    {
        var message = BeatMessage.Interest(3, listening);
        var bytes = message.Encode();
        Assert.Equal(message, BeatMessage.Parse(bytes));
        Assert.Null(BeatMessage.Parse(bytes[..^1]));
        Assert.Null(BeatMessage.Parse([.. bytes, 0]));
        Assert.Null(BeatMessage.Parse(BeatMessage.Interest(double.NaN, listening).Encode()));
    }

    [Fact]
    public void BeatMessage_CarriesOnlyTimingAndDanceInputs()
    {
        var groove = new Groove(123.75, 128.5, 0.82, MusicMood.Wild, HasBeat: false, IsTaught: true, Section: SongSection.Chorus);
        var sent = BeatMessage.Beat(9876.543, groove);

        var bytes = sent.Encode();
        var parsed = BeatMessage.Parse(bytes);

        Assert.Equal(BeatMessage.BeatSize, bytes.Length);
        Assert.NotNull(parsed);
        Assert.Equal(BeatMessageKind.Beat, parsed!.Kind);
        Assert.Equal(9876.543, parsed.SentAt);
        Assert.Equal(groove with { IsTaught = false, Section = SongSection.Verse }, parsed.Groove);
        Assert.Equal(bytes, BeatMessage.Beat(sent.SentAt, groove with { IsTaught = false, Section = SongSection.Quiet }).Encode());
    }

    [Fact]
    public void StopPingPong_RoundTrip()
    {
        var stop = BeatMessage.Parse(BeatMessage.Stop(42.25).Encode());
        Assert.NotNull(stop);
        Assert.Equal(BeatMessageKind.Stop, stop!.Kind);
        Assert.Equal(42.25, stop.SentAt);

        var ping = BeatMessage.Parse(BeatMessage.Ping(10.5).Encode());
        Assert.NotNull(ping);
        Assert.Equal(BeatMessageKind.Ping, ping!.Kind);
        Assert.Equal(10.5, ping.SentAt);

        var pong = BeatMessage.Parse(BeatMessage.Pong(10.5, 1245.1, 1245.125).Encode());
        Assert.NotNull(pong);
        Assert.Equal(BeatMessageKind.Pong, pong!.Kind);
        Assert.Equal(10.5, pong.PingSentAt);
        Assert.Equal(1245.1, pong.PingReceivedAt);
        Assert.Equal(1245.125, pong.SentAt);
    }

    [Fact]
    public void Parse_RejectsBrokenInputsWithoutThrowing()
    {
        var valid = BeatMessage.Beat(10.0, new Groove(4.0, 120.0, 0.5, MusicMood.Happy, true, false, SongSection.Verse)).Encode();

        // Empty and truncated
        Assert.Null(BeatMessage.Parse(ReadOnlySpan<byte>.Empty));
        Assert.Null(BeatMessage.Parse(new byte[] { BeatMessage.Version }));
        Assert.Null(BeatMessage.Parse(valid.AsSpan(0, valid.Length - 1)));

        // Extra trailing byte
        Assert.Null(BeatMessage.Parse(valid.Concat(new byte[] { 0 }).ToArray()));

        // Wrong version and unknown kind
        var badVersion = (byte[])valid.Clone();
        badVersion[0] = 99;
        Assert.Null(BeatMessage.Parse(badVersion));

        var badKind = (byte[])valid.Clone();
        badKind[1] = 77;
        Assert.Null(BeatMessage.Parse(badKind));

        // NaN / Infinity in SentAt, Beats, Bpm, Energy
        foreach (var offset in new[] { 2, 10, 18, 26 })
        {
            foreach (var bad in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity })
            {
                var copy = (byte[])valid.Clone();
                BinaryPrimitives.WriteDoubleLittleEndian(copy.AsSpan(offset, 8), bad);
                Assert.Null(BeatMessage.Parse(copy));
            }
        }

        // Negative beats
        var negBeats = (byte[])valid.Clone();
        BinaryPrimitives.WriteDoubleLittleEndian(negBeats.AsSpan(10, 8), -0.1);
        Assert.Null(BeatMessage.Parse(negBeats));
        BinaryPrimitives.WriteDoubleLittleEndian(negBeats.AsSpan(10, 8), BeatMessage.MaxBeats * 2);
        Assert.Null(BeatMessage.Parse(negBeats));

        // Out-of-range BPM
        foreach (var badBpm in new[] { 0.0, -120.0, BeatMessage.MinBpm - 0.1, BeatMessage.MaxBpm + 0.1 })
        {
            var copy = (byte[])valid.Clone();
            BinaryPrimitives.WriteDoubleLittleEndian(copy.AsSpan(18, 8), badBpm);
            Assert.Null(BeatMessage.Parse(copy));
        }

        // Out-of-range Energy
        foreach (var badEnergy in new[] { -0.01, 1.01 })
        {
            var copy = (byte[])valid.Clone();
            BinaryPrimitives.WriteDoubleLittleEndian(copy.AsSpan(26, 8), badEnergy);
            Assert.Null(BeatMessage.Parse(copy));
        }

        // Undefined enum values
        var badMood = (byte[])valid.Clone();
        badMood[34] = 127;
        Assert.Null(BeatMessage.Parse(badMood));
        Assert.Null(BeatMessage.Parse(BeatMessage.Ping(-1).Encode()));
        Assert.Null(BeatMessage.Parse(BeatMessage.Stop(BeatMessage.MaxTime + 1).Encode()));

        // Broken Ping / Pong / Stop
        var badStop = BeatMessage.Stop(1.0).Encode();
        BinaryPrimitives.WriteDoubleLittleEndian(badStop.AsSpan(2, 8), double.NaN);
        Assert.Null(BeatMessage.Parse(badStop));

        var badPing = BeatMessage.Ping(1.0).Encode();
        Assert.Null(BeatMessage.Parse(badPing.AsSpan(0, badPing.Length - 1)));

        var badPong = BeatMessage.Pong(1.0, 2.0, 2.1).Encode();
        BinaryPrimitives.WriteDoubleLittleEndian(badPong.AsSpan(10, 8), double.PositiveInfinity);
        Assert.Null(BeatMessage.Parse(badPong));
        Assert.Null(BeatMessage.Parse(BeatMessage.Pong(1, 2, 1.99).Encode()));
    }

    [Fact]
    public void ClockOffset_BoundsAsymmetry_RejectsInvalidAndExpiresOldSamples()
    {
        var clock = new ClockOffset();
        const double trueOffset = 50.0;

        // Invalid samples ignored
        Assert.False(clock.AddSample(10.0, 60.0, 9.5)); // negative delay
        Assert.False(clock.AddSample(double.NaN, 60.0, 10.0));
        Assert.False(clock.HasOffset);

        // Uneven delays: sample with smallest delay (0.006s) wins over noisy 0.08s sample
        Assert.True(clock.AddSample(1.0, 1.0 + trueOffset + 0.01, 1.08));
        Assert.True(clock.AddSample(2.0, 2.0 + trueOffset + 0.003, 2.006));
        Assert.True(clock.AddSample(3.0, 3.0 + trueOffset + 0.05, 3.09));
        Assert.InRange(Math.Abs(clock.Offset - trueOffset), 0, 0.005);
        Assert.Equal(0.006, clock.BestDelay, 6);

        // Bounded sample count + follows slow drift
        for (var i = 4; i <= 20; i++)
        {
            var drifted = trueOffset + i * 0.01;
            Assert.True(clock.AddSample(i, i + drifted + 0.005, i + 0.01));
        }
        Assert.Equal(ClockOffset.WindowSize, clock.SampleCount);
        Assert.InRange(Math.Abs(clock.Offset - (trueOffset + 0.20)), 0, 0.08);

        Assert.False(clock.AddSample(21, 71, 22));
        Assert.True(clock.AddSample(100, 150.15, 150.17, 100.17));
        Assert.Equal(1, clock.SampleCount);
        Assert.True(clock.AddSample(101, 151, 151.02, 101.17));
        Assert.Equal(50, clock.Offset, 6);
    }

    [Fact]
    public void GrooveSender_SendsOnChanges_KeepAlive_AndCapsRate()
    {
        var sender = new GrooveSender();
        var g = new Groove(1.0, 120.0, 0.5, MusicMood.Happy, true, false, SongSection.Verse);

        // Nothing sent while stopped initially
        Assert.Null(sender.Update(0.0, null));

        // Start sends immediately
        Assert.Equal(BeatMessageKind.Beat, sender.Update(1.0, g)?.Kind);

        // No change within keepalive interval -> silent
        Assert.Null(sender.Update(1.5, g with { Beats = 2.0 }));

        // Keepalive after 1 second
        Assert.Equal(BeatMessageKind.Beat, sender.Update(2.0, g with { Beats = 3.0 })?.Kind);

        // Mood change sends immediately (once MinInterval passed)
        Assert.Null(sender.Update(2.05, g with { Mood = MusicMood.Sad })); // rate-capped
        Assert.Equal(BeatMessageKind.Beat, sender.Update(2.13, g with { Mood = MusicMood.Sad })?.Kind);

        // Local teaching and arrangement flags never cause another packet.
        Assert.Null(sender.Update(2.3, g with { Mood = MusicMood.Sad, Section = SongSection.Chorus, IsTaught = true }));

        // Noticeable tempo change sends
        Assert.Equal(BeatMessageKind.Beat, sender.Update(2.5, g with { Mood = MusicMood.Sad, Section = SongSection.Chorus, Bpm = 125.0 })?.Kind);

        // Stop sends
        Assert.Equal(BeatMessageKind.Stop, sender.Update(2.7, null)?.Kind);
        // Repeated stop does not spam
        Assert.Null(sender.Update(5.0, null));

        // Never more than 8 messages per second under constant mood flipping
        var count = 0;
        for (var i = 0; i < 100; i++)
        {
            var t = 10.0 + i * 0.01;
            var mood = i % 2 == 0 ? MusicMood.Happy : MusicMood.Wild;
            if (sender.Update(t, g with { Mood = mood }) != null) count++;
        }
        Assert.InRange(count, 1, 8);
    }

    [Fact]
    public void GrooveFollower_HandlesStopTimeoutAndRejectsReplaysEvenAfterSilence()
    {
        var follower = new GrooveFollower();

        // First beat at t=10
        Assert.True(follower.Receive(BeatMessage.Beat(10.0, new Groove(10.0, 120.0, 0.6, MusicMood.Happy)), 10.0));

        // Small backward correction (0.4 beat behind): must stay monotonic, never decrease
        Assert.True(follower.Receive(BeatMessage.Beat(10.5, new Groove(10.6, 120.0, 0.6, MusicMood.Happy)), 10.5));
        var prev = follower.At(10.5)!.Value.Beats;
        for (var i = 1; i <= 20; i++)
        {
            var b = follower.At(10.5 + i * 0.05)!.Value.Beats;
            Assert.True(b >= prev, $"Beats moved backwards: {prev} -> {b}");
            prev = b;
        }

        // Old message ignored
        Assert.False(follower.Receive(BeatMessage.Beat(10.2, new Groove(99.0, 120.0, 0.6, MusicMood.Sad)), 11.6));
        Assert.Equal(MusicMood.Happy, follower.At(11.6)!.Value.Mood);

        // Big difference jumps immediately
        Assert.True(follower.Receive(BeatMessage.Beat(12.0, new Groove(50.0, 120.0, 0.7, MusicMood.Wild)), 12.0));
        Assert.InRange(follower.At(12.0)!.Value.Beats, 49.99, 50.01);

        // Timeout after 3s without message
        Assert.NotNull(follower.At(14.9));
        Assert.Null(follower.At(15.0));

        Assert.False(follower.Receive(BeatMessage.Beat(0.5, new Groove(1.0, 120.0, 0.5, MusicMood.Calm)), 15.1));
        Assert.Null(follower.At(15.2));
        Assert.True(follower.Receive(BeatMessage.Beat(15.2, new Groove(0.2, 120.0, 0.5, MusicMood.Tender)), 15.25));
        Assert.Equal(MusicMood.Tender, follower.At(15.3)!.Value.Mood);

        // Stop immediately yields null
        Assert.True(follower.Receive(BeatMessage.Stop(15.4), 15.4));
        Assert.Null(follower.At(15.4));
    }

    [Fact]
    public void Simulation_TwoClocks1234_5sApart_RandomDelay_Within0_1BeatAfter3s()
    {
        const double offset = 1234.5; // remote = local + 1234.5
        const double bpm = 120.0;
        const double duration = 60.0;
        const double tick = 0.05;

        var rng = new Random(42);
        var sender = new GrooveSender();
        var clock = new ClockOffset();
        var follower = new GrooveFollower(clock);

        var inFlight = new List<(double ArriveAt, BeatMessage Msg)>();
        var nextPing = 0.0;
        var maxErrorAfter3s = 0.0;

        for (var i = 0; i <= (int)Math.Round(duration / tick); i++)
        {
            var localNow = i * tick;
            var remoteNow = localNow + offset;

            // Sender updates and queues a beat message with 5–40 ms one-way delay
            var trueBeats = localNow * (bpm / 60.0);
            if (sender.Update(remoteNow, new Groove(trueBeats, bpm, 0.65, MusicMood.Happy)) is { } beatMsg)
            {
                var delay = 0.005 + rng.NextDouble() * 0.035;
                var wire = BeatMessage.Parse(beatMsg.Encode())!;
                inFlight.Add((localNow + delay, wire));
            }

            // Periodic ping/pong every 0.5s with 5–40 ms delay each way
            if (localNow >= nextPing)
            {
                nextPing = localNow + 0.5;
                var up = 0.005 + rng.NextDouble() * 0.035;
                var down = 0.005 + rng.NextDouble() * 0.035;
                var ping = BeatMessage.Parse(BeatMessage.Ping(localNow).Encode())!;
                var pongAt = localNow + up + offset;
                var pong = BeatMessage.Parse(BeatMessage.Pong(ping.SentAt, pongAt, pongAt).Encode())!;
                inFlight.Add((localNow + up + down, pong));
            }

            // Deliver arrived messages using their actual arrival time (not quantized to the 50 ms frame tick).
            for (var j = inFlight.Count - 1; j >= 0; j--)
            {
                if (inFlight[j].ArriveAt > localNow) continue;
                var (arriveAt, msg) = inFlight[j];
                inFlight.RemoveAt(j);
                if (msg.Kind == BeatMessageKind.Pong)
                    clock.AddSample(msg.PingSentAt, msg.SentAt, arriveAt);
                else
                    follower.Receive(msg, arriveAt);
            }

            var followed = follower.At(localNow);
            if (localNow >= 3.0)
            {
                Assert.NotNull(followed);
                var error = Math.Abs(followed!.Value.Beats - trueBeats);
                if (error > maxErrorAfter3s) maxErrorAfter3s = error;
            }
        }

        Assert.InRange(maxErrorAfter3s, 0, 0.1);
    }
}
