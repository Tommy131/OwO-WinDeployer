using System.Buffers.Binary;

namespace OwOWinDeployer.App.Services.Link.Input;

internal enum InputKind : byte
{
    Layout = 1, Enter, Move, Key, Button, Wheel, Heartbeat, Reply, Leave, Return, Blocked, CarryEnd,
}

internal readonly record struct InputPacket(InputKind Kind, uint Lease = 0, int A = 0, int B = 0, long Revision = 0)
{
    public const int MaxBytes = 18;
    public const int MoveLimit = 65536;
    public const int EdgeUnits = 65535;
    internal const int PauseScan = 0x245;
    public int Position => A & EdgeUnits;
    public bool Carrying => (A & 65536) != 0;

    public byte[] Encode(uint sequence)
    {
        var bytes = new byte[Size(Kind)];
        bytes[0] = 1;
        bytes[1] = (byte)Kind;
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(2), sequence);
        if (Kind == InputKind.Layout)
        {
            bytes[6] = (byte)A;
            BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(7), Revision);
            return bytes;
        }
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(6), Lease);
        if (bytes.Length >= 14) BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(10), A);
        if (bytes.Length >= 18) BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(14), B);
        if (Kind == InputKind.Enter) bytes[14] = (byte)B;
        return bytes;
    }

    public static bool TryDecode(ReadOnlySpan<byte> bytes, out uint sequence, out InputPacket packet)
    {
        packet = default;
        sequence = 0;
        if (bytes.Length < 6 || bytes[0] != 1) return false;
        var kind = (InputKind)bytes[1];
        if (bytes.Length != Size(kind) && !(kind == InputKind.Blocked && bytes.Length == 10)) return false;
        sequence = BinaryPrimitives.ReadUInt32LittleEndian(bytes[2..]);
        if (sequence == 0) return false;
        if (kind == InputKind.Layout)
        {
            var revision = BinaryPrimitives.ReadInt64LittleEndian(bytes[7..]);
            if (bytes[6] > 3 || revision <= 0) return false;
            packet = new(kind, A: bytes[6], Revision: revision);
            return true;
        }
        var lease = BinaryPrimitives.ReadUInt32LittleEndian(bytes[6..]);
        if (lease == 0) return false;
        var a = bytes.Length >= 14 ? BinaryPrimitives.ReadInt32LittleEndian(bytes[10..]) : 0;
        var b = bytes.Length >= 18 ? BinaryPrimitives.ReadInt32LittleEndian(bytes[14..]) : kind == InputKind.Enter ? bytes[14] : 0;
        if (!(kind switch
        {
            InputKind.Enter => a is >= 0 and <= 131071 && b is >= 0 and <= 3,
            InputKind.Return => a is >= -1 and <= 131071,
            InputKind.CarryEnd => a is 0 or 1,
            InputKind.Blocked => a is >= 0 and <= 2,
            InputKind.Move => a is >= -MoveLimit and <= MoveLimit && b is >= -MoveLimit and <= MoveLimit,
            InputKind.Key => IsScan(a) && b is 0 or 1,
            InputKind.Button => a is >= 1 and <= 5 && b is 0 or 1,
            InputKind.Wheel => a is >= short.MinValue and <= short.MaxValue && a != 0 && b is 0 or 1,
            _ => true,
        })) return false;
        packet = new(kind, lease, a, b);
        return true;
    }

    internal static bool IsScan(int key) => key == PauseScan || key is >= 1 and <= 0x17F && (key & 0xFF) is >= 1 and <= 0x7F;

    private static int Size(InputKind kind) => kind switch
    {
        InputKind.Layout or InputKind.Enter => 15,
        InputKind.Move or InputKind.Key or InputKind.Button or InputKind.Wheel => 18,
        InputKind.Return or InputKind.CarryEnd or InputKind.Blocked => 14,
        InputKind.Heartbeat or InputKind.Reply or InputKind.Leave => 10,
        _ => -1,
    };
}
