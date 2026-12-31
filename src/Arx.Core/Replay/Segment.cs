using System.Buffers;
using System.Buffers.Binary;
using System.Text.Json;
using Arx.Core.Util;

namespace Arx.Core.Replay;

/// <summary>Position d'une image clé dans un segment.</summary>
public readonly record struct KeyframeMark(long Pts, long Offset);

/// <summary>
/// Quelques secondes de paquets, commençant par une image clé. Le comptage de références permet à
/// une sauvegarde de lire un segment pendant que le buffer l'oublie.
/// </summary>
public abstract class Segment
{
    private static ReadOnlySpan<byte> FileMagic => "ARXSEG01"u8;
    private const int MaxPacketBytes = 64 * 1024 * 1024;

    private readonly Lock _gate = new();
    private readonly List<KeyframeMark> _keyframes = [];
    private int _references = 1;

    protected Segment(EpochInfo epoch) => Epoch = epoch;

    public EpochInfo Epoch { get; }
    public long StartPts { get; private set; } = long.MaxValue;
    public long EndPts { get; private set; } = long.MinValue;
    public long Length { get; private set; }

    /// <summary>Position du premier paquet.</summary>
    public long HeaderLength { get; private set; }
    public bool IsEmpty => EndPts == long.MinValue;
    public long StartTicks => Epoch.OriginTicks + MediaTime.ToTicks(StartPts);
    public long EndTicks => Epoch.OriginTicks + MediaTime.ToTicks(EndPts);

    /// <summary>Emplacement sur disque, ou nul si le segment est en mémoire.</summary>
    public virtual string? FilePath => null;

    protected abstract void WriteCore(ReadOnlySpan<byte> data);
    protected abstract int ReadCore(long offset, Span<byte> target);
    protected abstract void Release();

    /// <summary>Rend lisibles les données ajoutées et renvoie la longueur réellement lisible.</summary>
    protected virtual long MakeReadable() => long.MaxValue;

    /// <summary>Le segment est complet : libère ses tampons d'écriture.</summary>
    protected virtual void SealCore() { }

    public void Seal()
    {
        lock (_gate) SealCore();
    }

    protected void WriteFileHeader()
    {
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(Epoch, ReplayJson.Default.EpochInfo);
        Span<byte> prefix = stackalloc byte[12];
        FileMagic.CopyTo(prefix);
        BinaryPrimitives.WriteInt32LittleEndian(prefix[8..], json.Length);
        WriteCore(prefix);
        WriteCore(json);
        Length = HeaderLength = prefix.Length + json.Length;
    }

    public void Append(in PacketHeader header, ReadOnlySpan<byte> payload)
    {
        Span<byte> encoded = stackalloc byte[PacketHeader.EncodedSize];
        header.Write(encoded);
        lock (_gate)
        {
            WriteCore(encoded);
            WriteCore(payload);
            Track(header, Length);
            Length += encoded.Length + payload.Length;
        }
    }

    private void Track(in PacketHeader header, long offset)
    {
        // Le son arrive avec un léger retard : seule la vidéo définit les bornes d'un segment.
        if (Epoch.Streams[header.Stream].Kind != StreamKind.Video) return;
        if (header.IsKey)
            _keyframes.Add(new KeyframeMark(header.Pts, offset));
        StartPts = Math.Min(StartPts, header.Pts);
        EndPts = Math.Max(EndPts, header.Pts + header.Duration);
    }

    /// <summary>Dernière image clé située à <paramref name="pts"/> ou avant, sinon la première du segment.</summary>
    public KeyframeMark? KeyframeAtOrBefore(long pts)
    {
        lock (_gate)
        {
            KeyframeMark? best = null;
            foreach (var mark in _keyframes)
            {
                if (best is not null && mark.Pts > pts) break;
                best = mark;
            }
            return best;
        }
    }

    public bool TryAddReference()
    {
        lock (_gate)
        {
            if (_references == 0) return false;
            _references++;
            return true;
        }
    }

    public void RemoveReference()
    {
        lock (_gate)
        {
            if (_references == 0 || --_references > 0) return;
            Release();
        }
    }

    /// <summary>Lit les paquets présents au moment de l'appel, à partir d'une position connue.</summary>
    public IEnumerable<SegmentPacket> ReadPackets(long offset)
    {
        long end;
        lock (_gate)
        {
            end = Math.Min(MakeReadable(), Length);
        }

        byte[] buffer = ArrayPool<byte>.Shared.Rent(256 * 1024);
        try
        {
            while (offset + PacketHeader.EncodedSize <= end)
            {
                if (!ReadExactly(offset, buffer.AsSpan(0, PacketHeader.EncodedSize))) yield break;
                if (!PacketHeader.TryRead(buffer, out var header) || header.Size > MaxPacketBytes) yield break;
                offset += PacketHeader.EncodedSize;
                if (offset + header.Size > end) yield break;

                if (header.Size > buffer.Length)
                {
                    ArrayPool<byte>.Shared.Return(buffer);
                    buffer = ArrayPool<byte>.Shared.Rent(header.Size);
                }
                if (!ReadExactly(offset, buffer.AsSpan(0, header.Size))) yield break;
                offset += header.Size;
                yield return new SegmentPacket(header, new ReadOnlyMemory<byte>(buffer, 0, header.Size));
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private bool ReadExactly(long offset, Span<byte> target)
    {
        while (target.Length > 0)
        {
            int read = ReadCore(offset, target);
            if (read <= 0) return false;
            offset += read;
            target = target[read..];
        }
        return true;
    }

    /// <summary>Relit la description et reconstruit l'index d'un segment laissé par une exécution précédente.</summary>
    protected static EpochInfo ReadFileHeader(Func<long, byte[], int> read, out int headerLength)
    {
        byte[] prefix = new byte[12];
        if (read(0, prefix) != prefix.Length || !prefix.AsSpan(0, 8).SequenceEqual(FileMagic))
            throw new InvalidDataException("Ce fichier n'est pas un segment ARX.");
        int length = BinaryPrimitives.ReadInt32LittleEndian(prefix.AsSpan(8));
        if (length is <= 0 or > 1024 * 1024) throw new InvalidDataException("Description de segment invalide.");
        byte[] json = new byte[length];
        if (read(12, json) != length) throw new InvalidDataException("Description de segment tronquée.");
        headerLength = 12 + length;
        return JsonSerializer.Deserialize(json, ReplayJson.Default.EpochInfo)
            ?? throw new InvalidDataException("Description de segment vide.");
    }

    protected void Reindex(int headerLength, long fileLength)
    {
        HeaderLength = headerLength;
        Length = fileLength;
        long offset = headerLength;
        foreach (var packet in ReadPackets(headerLength))
        {
            Track(packet.Header, offset);
            offset += PacketHeader.EncodedSize + packet.Header.Size;
        }
        Length = offset;
    }
}

/// <summary>Les données ne sont valables que jusqu'au paquet suivant.</summary>
public readonly record struct SegmentPacket(PacketHeader Header, ReadOnlyMemory<byte> Payload);
