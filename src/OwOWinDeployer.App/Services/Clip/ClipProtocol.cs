using System.Buffers.Binary;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OwOWinDeployer.App.Services.Clip;

// ── handshake messages (plaintext JSON frames, exchanged before the session key exists) ──────────────
// Initiator → joiner: ClipHello once. Joiner → initiator: accepted protocol number. Then, per PIN attempt:
//   initiator ClipRound1 → joiner ClipReplyB → initiator ClipRound2 → joiner ClipConfirmB → initiator ClipAuthA.
// The numbers are J-PAKE values (see ClipPake); System.Text.Json writes byte[] as base64.

/// <summary>Initiator → joiner: announce identity and protocol version.</summary>
public sealed class ClipHello
{
    public string Magic { get; set; } = ClipEdition.Magic;
    public int Proto { get; set; } = ClipEdition.Proto;
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
}

/// <summary>J-PAKE round 1: two ephemeral public values, each with a proof that the sender knows its exponent.</summary>
public sealed class ClipRound1
{
    public byte[]? Gx1 { get; set; }
    public byte[]? Gx2 { get; set; }
    public byte[][]? ProofX1 { get; set; }
    public byte[][]? ProofX2 { get; set; }
}

/// <summary>J-PAKE round 2: the value that mixes in the PIN, with its proof.</summary>
public sealed class ClipRound2
{
    public byte[]? A { get; set; }
    public byte[][]? Proof { get; set; }
}

/// <summary>Joiner → initiator: identity plus the joiner's rounds 1 and 2.</summary>
public sealed class ClipReplyB
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public ClipRound1? Round1 { get; set; }
    public ClipRound2? Round2 { get; set; }
}

/// <summary>Joiner → initiator: proof that the joiner reached the shared secret.</summary>
public sealed class ClipConfirmB
{
    public byte[]? Tag { get; set; }
}

/// <summary>Initiator → joiner: accept/reject + (on accept) the initiator's own proof.</summary>
public sealed class ClipAuthA
{
    public bool Ok { get; set; }
    public byte[]? Tag { get; set; }
}

// ── session messages (carried inside AES-GCM frames after pairing) ───────────────────────────────────

public enum ClipWireKind { Unknown, Entry, Delete, HistoryEntry, DeleteBatch, Clock }

/// <summary>One application message over an established (encrypted) link.</summary>
public sealed class ClipWire
{
    public ClipWireKind Kind { get; set; }
    /// <summary>One live or catch-up entry.</summary>
    public ClipEntry? Entry { get; set; }
    /// <summary>Target id for <see cref="ClipWireKind.Delete"/>.</summary>
    public string? EntryId { get; set; }
    [JsonConverter(typeof(ClipDeletedIdsConverter))]
    public string[]? DeletedIds { get; set; }
    public long? ClockStamp { get; set; }
    public long? ClockSequence { get; set; }
}

internal sealed class ClipDeletedIdsConverter : JsonConverter<string[]>
{
    public ClipDeletedIdsConverter() { }

    public override string[] Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException();
        var ids = new List<string>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (ids.Count >= ClipBoardSync.DeleteBatchSize || reader.TokenType != JsonTokenType.String
                || reader.ValueSpan.Length > 128 * 6 || reader.GetString() is not { Length: > 0 and <= 128 } id)
                throw new JsonException();
            ids.Add(id);
        }
        if (reader.TokenType != JsonTokenType.EndArray) throw new JsonException();
        return ids.ToArray();
    }

    public override void Write(Utf8JsonWriter writer, string[] value, JsonSerializerOptions options)
        => JsonSerializer.Serialize(writer, value, options);
}

/// <summary>Length-prefixed framing + JSON (de)serialization over a stream. Each frame is a 4-byte
/// big-endian length followed by that many bytes (a plaintext JSON handshake message, or an AES-GCM
/// sealed session message). A hard cap rejects absurd lengths so a hostile/garbled peer can't OOM us.</summary>
public static class ClipProtocol
{
    /// <summary>Max single frame. Covers the largest allowed image entry (≤16 MB PNG) after base64 (~1.37×)
    /// plus JSON overhead, with headroom. A hard cap so a hostile/garbled peer can't make us allocate wildly.</summary>
    public const int MaxFrame = 32 * 1024 * 1024;

    /// <summary>Max handshake frame. The peer is not authenticated yet and the real messages are a few KB.</summary>
    public const int MaxHandshakeFrame = 16 * 1024;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    public static byte[] ToJson<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, JsonOpts);
    public static T? FromJson<T>(byte[] bytes) => JsonSerializer.Deserialize<T>(bytes, JsonOpts);

    public static async Task WriteFrameAsync(Stream s, byte[] payload, CancellationToken ct)
    {
        if (payload.Length > MaxFrame) throw new IOException($"frame too large: {payload.Length}");
        var header = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(header, payload.Length);
        await s.WriteAsync(header, ct);
        await s.WriteAsync(payload, ct);
        await s.FlushAsync(ct);
    }

    /// <summary>Read one frame, or null on a clean EOF (peer closed). Throws on a malformed / oversized frame.</summary>
    public static async Task<byte[]?> ReadFrameAsync(Stream s, CancellationToken ct, int maxLength = MaxFrame)
    {
        var header = new byte[4];
        if (!await ReadExactAsync(s, header, ct)) return null;
        var len = BinaryPrimitives.ReadInt32BigEndian(header);
        if (len < 0 || len > maxLength) throw new IOException($"bad frame length: {len}");
        var buf = new byte[len];
        if (len > 0 && !await ReadExactAsync(s, buf, ct)) return null;
        return buf;
    }

    private static async Task<bool> ReadExactAsync(Stream s, byte[] buf, CancellationToken ct)
    {
        var off = 0;
        while (off < buf.Length)
        {
            var n = await s.ReadAsync(buf.AsMemory(off), ct);
            if (n == 0) return false;   // EOF
            off += n;
        }
        return true;
    }
}
