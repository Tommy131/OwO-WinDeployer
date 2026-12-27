using System.IO;
using OwOWinDeployer.App.Services.Clip;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public sealed class ClipPairingTests
{
    [Fact]
    public void Session_key_depends_on_secrets_that_are_never_sent()
    {
        var first = Exchange("482913", "482913");
        var second = Exchange("482913", "482913");

        Assert.True(first.Verified);
        Assert.Equal(first.InitiatorKey, first.JoinerKey);
        Assert.NotEqual(first.InitiatorKey, second.InitiatorKey);   // the PIN alone does not reproduce it
    }

    [Fact]
    public void Different_pins_disagree()
    {
        var x = Exchange("482913", "482914");

        Assert.False(x.Verified);
        Assert.NotEqual(x.InitiatorKey, x.JoinerKey);
    }

    public static TheoryData<string> Tamperings => new() { "value", "proof", "missing", "one", "huge" };

    [Theory]
    [MemberData(nameof(Tamperings))]
    public void Tampered_values_are_rejected(string how)
    {
        var message = new ClipPake(initiator: true, "a", "482913").Round1();
        switch (how)
        {
            case "value": message.Gx1![^1] ^= 1; break;
            case "proof": message.ProofX1![1][^1] ^= 1; break;
            case "missing": message.ProofX2 = null; break;
            case "one": message.Gx2 = [1]; break;
            case "huge": message.Gx1 = new byte[10_000]; message.Gx1[^1] = 2; break;
        }
        var joiner = new ClipPake(initiator: false, "b", "482913");
        joiner.Round1();

        Assert.Throws<IOException>(() => joiner.AcceptRound1(message, "a"));
    }

    private static (bool Verified, byte[] InitiatorKey, byte[] JoinerKey) Exchange(string pinA, string pinB)
    {
        var a = new ClipPake(initiator: true, "a", pinA);
        var b = new ClipPake(initiator: false, "b", pinB);
        var a1 = a.Round1();
        var b1 = b.Round1();
        a.AcceptRound1(b1, "b");
        b.AcceptRound1(a1, "a");
        var a2 = a.Round2();
        var b2 = b.Round2();
        a.AcceptRound2(b2, "b");
        b.AcceptRound2(a2, "a");
        var tagA = a.Confirm();
        var tagB = b.Confirm();
        var verified = a.Verify(tagB, "b") & b.Verify(tagA, "a");
        return (verified, a.SessionKey(), b.SessionKey());
    }
}
