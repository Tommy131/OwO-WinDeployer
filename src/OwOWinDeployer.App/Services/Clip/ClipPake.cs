using System.IO;
using System.Security.Cryptography;
using OwOWinDeployer.Core.I18n;
using Org.BouncyCastle.Crypto.Agreement.JPake;
using Org.BouncyCastle.Math;
using CryptoException = Org.BouncyCastle.Crypto.CryptoException;

namespace OwOWinDeployer.App.Services.Clip;

/// <summary>One side of one J-PAKE exchange (RFC 8236) over the pairing PIN. The protocol and its group
/// arithmetic are BouncyCastle's; this class only moves its values on and off the wire.
///
/// An instance is good for exactly one PIN attempt, and the calls must follow the order
/// <see cref="Round1"/> → <see cref="AcceptRound1"/> → <see cref="Round2"/> → <see cref="AcceptRound2"/> →
/// <see cref="Confirm"/> → <see cref="Verify"/> → <see cref="SessionKey"/>.</summary>
internal sealed class ClipPake
{
    /// <summary>A number of the 3072-bit group, plus a sign byte. Anything longer is rejected before any
    /// arithmetic, so a hostile peer can't make us exponentiate with a huge value.</summary>
    private const int MaxNumberBytes = 385;

    private readonly bool _initiator;
    private readonly JPakeParticipant _self;
    private BigInteger? _keyingMaterial;

    public ClipPake(bool initiator, string selfId, string pin)
    {
        _initiator = initiator;
        _self = new JPakeParticipant(Participant(initiator, selfId), pin.ToCharArray(), JPakePrimeOrderGroups.NIST_3072);
    }

    /// <summary>The role is part of the participant id, so a message can't be reflected back at its sender
    /// and two installs that share an instance id (a copied data folder) can still pair.</summary>
    private static string Participant(bool initiator, string id) => (initiator ? "initiator:" : "joiner:") + id;
    private string Peer(string peerId) => Participant(!_initiator, peerId);

    public ClipRound1 Round1()
    {
        var p = _self.CreateRound1PayloadToSend();
        return new ClipRound1
        {
            Gx1 = p.Gx1.ToByteArray(), Gx2 = p.Gx2.ToByteArray(),
            ProofX1 = Pack(p.KnowledgeProofForX1), ProofX2 = Pack(p.KnowledgeProofForX2),
        };
    }

    public void AcceptRound1(ClipRound1? m, string peerId)
    {
        if (m == null) throw Bad();
        var payload = new JPakeRound1Payload(Peer(peerId), Number(m.Gx1), Number(m.Gx2), Proof(m.ProofX1), Proof(m.ProofX2));
        try { _self.ValidateRound1PayloadReceived(payload); }
        catch (CryptoException) { throw Bad(); }
    }

    public ClipRound2 Round2()
    {
        var p = _self.CreateRound2PayloadToSend();
        return new ClipRound2 { A = p.A.ToByteArray(), Proof = Pack(p.KnowledgeProofForX2s) };
    }

    public void AcceptRound2(ClipRound2? m, string peerId)
    {
        if (m == null) throw Bad();
        var payload = new JPakeRound2Payload(Peer(peerId), Number(m.A), Proof(m.Proof));
        try { _self.ValidateRound2PayloadReceived(payload); }
        catch (CryptoException) { throw Bad(); }
    }

    /// <summary>Compute the shared secret and our proof that we hold it. The proof lets its receiver test
    /// one PIN guess, so the initiator sends its own only after the joiner's has checked out.</summary>
    public byte[] Confirm()
    {
        _keyingMaterial = _self.CalculateKeyingMaterial();
        return _self.CreateRound3PayloadToSend(_keyingMaterial).MacTag.ToByteArray();
    }

    /// <summary>False when the peer derived a different secret, which means its PIN differs.</summary>
    public bool Verify(byte[]? tag, string peerId)
    {
        var payload = new JPakeRound3Payload(Peer(peerId), Number(tag, signed: true));
        try { _self.ValidateRound3PayloadReceived(payload, _keyingMaterial); return true; }
        catch (CryptoException) { return false; }
    }

    public byte[] SessionKey() => ClipCrypto.DeriveSessionKey(_keyingMaterial!.ToByteArrayUnsigned());

    private static byte[][] Pack(BigInteger[] proof) => Array.ConvertAll(proof, n => n.ToByteArray());

    private static BigInteger[] Proof(byte[][]? wire)
        => wire is { Length: 2 } ? [Number(wire[0]), Number(wire[1])] : throw Bad();

    private static BigInteger Number(byte[]? wire, bool signed = false)
    {
        if (wire is not { Length: > 0 and <= MaxNumberBytes }) throw Bad();
        var n = new BigInteger(wire);
        if (!signed && n.SignValue < 0) throw Bad();
        return n;
    }

    private static IOException Bad() => new(Localizer.T("clip.err.badHandshake"));
}
