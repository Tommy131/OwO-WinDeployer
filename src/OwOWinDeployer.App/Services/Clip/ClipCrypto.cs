using System.Security.Cryptography;

namespace OwOWinDeployer.App.Services.Clip;

/// <summary>
/// Crypto primitives for PIN pairing and the encrypted link.
///
/// Threat model: a LAN with passive sniffers and possible active attackers, and a 6-digit PIN conveyed
/// out-of-band (the initiator reads it off-screen to the joiner). So few PINs exist that nothing on the wire
/// may let anyone test a guess offline. Pairing therefore uses a PAKE, J-PAKE (<see cref="ClipPake"/>): a
/// sniffer can neither recover the PIN nor derive the session key, even if it learns the PIN later, and an
/// active attacker gets one online guess per attempt. Attempts are capped per invite, and an invite expires.
/// </summary>
public static class ClipCrypto
{
    private const int KeySize = 32;     // 256-bit
    private const int GcmNonce = 12;
    private const int GcmTag = 16;

    /// <summary>A random 6-digit PIN (zero-padded), e.g. "048213".</summary>
    public static string NewPin() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");

    public static byte[] RandomBytes(int n) => RandomNumberGenerator.GetBytes(n);

    /// <summary>Derive the per-session AES key from the secret the PAKE agreed on (HKDF-SHA256).</summary>
    public static byte[] DeriveSessionKey(byte[] sharedSecret) => HKDF.DeriveKey(HashAlgorithmName.SHA256,
        sharedSecret, KeySize, salt: null, info: "owo-clip-session-v2"u8.ToArray());

    /// <summary>AES-256-GCM seal: returns nonce(12) ‖ tag(16) ‖ ciphertext.</summary>
    public static byte[] Encrypt(byte[] key, byte[] plaintext)
    {
        var nonce = RandomBytes(GcmNonce);
        var tag = new byte[GcmTag];
        var ct = new byte[plaintext.Length];
        using var gcm = new AesGcm(key, GcmTag);
        gcm.Encrypt(nonce, plaintext, ct, tag);
        return Concat(nonce, tag, ct);
    }

    /// <summary>AES-256-GCM open of a blob produced by <see cref="Encrypt"/>; null on tamper / bad key.</summary>
    public static byte[]? Decrypt(byte[] key, byte[] blob)
    {
        try
        {
            if (blob.Length < GcmNonce + GcmTag) return null;
            var nonce = blob.AsSpan(0, GcmNonce);
            var tag = blob.AsSpan(GcmNonce, GcmTag);
            var ct = blob.AsSpan(GcmNonce + GcmTag);
            var pt = new byte[ct.Length];
            using var gcm = new AesGcm(key, GcmTag);
            gcm.Decrypt(nonce, ct, tag, pt);
            return pt;
        }
        catch { return null; }   // authentication failed → drop the frame
    }

    private static byte[] Concat(params byte[][] parts)
    {
        var len = 0;
        foreach (var p in parts) len += p.Length;
        var r = new byte[len];
        var o = 0;
        foreach (var p in parts) { Buffer.BlockCopy(p, 0, r, o, p.Length); o += p.Length; }
        return r;
    }
}
