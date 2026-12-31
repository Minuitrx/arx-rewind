using System.Buffers.Binary;

namespace Arx.Core.Replay;

[Flags]
public enum PacketFlags : byte
{
    None = 0,
    Key = 1,

    /// <summary>Des paquets manquent juste avant celui-ci.</summary>
    AfterGap = 2,
}

/// <summary>En-tête d'un paquet encodé. Les temps sont en 90 kHz depuis le début de l'époque.</summary>
public readonly record struct PacketHeader(byte Stream, PacketFlags Flags, long Pts, long Dts, int Duration, int Size)
{
    public const int EncodedSize = 32;
    private const uint Magic = 0x50585241; // "ARXP"

    public bool IsKey => (Flags & PacketFlags.Key) != 0;

    public void Write(Span<byte> target)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(target, Magic);
        target[4] = Stream;
        target[5] = (byte)Flags;
        target[6] = 0;
        target[7] = 0;
        BinaryPrimitives.WriteInt32LittleEndian(target[8..], Size);
        BinaryPrimitives.WriteInt32LittleEndian(target[12..], Duration);
        BinaryPrimitives.WriteInt64LittleEndian(target[16..], Pts);
        BinaryPrimitives.WriteInt64LittleEndian(target[24..], Dts);
    }

    public static bool TryRead(ReadOnlySpan<byte> source, out PacketHeader header)
    {
        header = default;
        if (source.Length < EncodedSize || BinaryPrimitives.ReadUInt32LittleEndian(source) != Magic) return false;
        int size = BinaryPrimitives.ReadInt32LittleEndian(source[8..]);
        if (size < 0) return false;
        header = new PacketHeader(
            source[4],
            (PacketFlags)source[5],
            BinaryPrimitives.ReadInt64LittleEndian(source[16..]),
            BinaryPrimitives.ReadInt64LittleEndian(source[24..]),
            BinaryPrimitives.ReadInt32LittleEndian(source[12..]),
            size);
        return true;
    }
}

/// <summary>Reçoit les paquets encodés, sur le fil d'écriture.</summary>
public interface IPacketSink
{
    void OnPacket(in PacketHeader header, ReadOnlySpan<byte> payload);
}
