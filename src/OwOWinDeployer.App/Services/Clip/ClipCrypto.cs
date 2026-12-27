using System.Security.Cryptography;

namespace OwOWinDeployer.App.Services.Clip;

internal static class ClipCrypto
{
    /// <summary>Derive the per-session AES key from the secret the PAKE agreed on (HKDF-SHA256).</summary>
    public static byte[] DeriveSessionKey(byte[] sharedSecret) => HKDF.DeriveKey(HashAlgorithmName.SHA256,
        sharedSecret, 32, salt: null, info: "owo-clip-session-v2"u8.ToArray());

}
