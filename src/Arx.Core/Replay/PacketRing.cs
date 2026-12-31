using System.Runtime.InteropServices;
using System.Threading;

namespace Arx.Core.Replay;

/// <summary>
/// Anneau natif à un producteur et un consommateur. Il sépare l'encodage de l'écriture : un disque
/// occupé ne doit pas faire sauter d'images. Taille fixe, aucune allocation par paquet.
/// </summary>
public sealed unsafe class PacketRing : IDisposable
{
    private const int Alignment = 8;
    private const int WrapMarker = -1;

    private readonly byte* _data;
    private readonly long _capacity;
    private readonly AutoResetEvent _available = new(false);
    private readonly AutoResetEvent _released = new(false);
    private long _head; // position d'écriture, monotone
    private long _tail; // position de lecture, monotone
    private long _peak;
    private volatile bool _completed;
    private bool _disposed;

    public PacketRing(int capacityBytes)
    {
        _capacity = Math.Max(64 * 1024, capacityBytes) / Alignment * Alignment;
        _data = (byte*)NativeMemory.Alloc((nuint)_capacity);
    }

    public long Capacity => _capacity;
    public long PeakUsage => Interlocked.Read(ref _peak);

    private static long RecordSize(int payload) =>
        (Alignment + PacketHeader.EncodedSize + (long)payload + Alignment - 1) / Alignment * Alignment;

    /// <summary>
    /// Copie un paquet dans l'anneau. S'il est plein, attend au plus <paramref name="timeout"/>,
    /// puis renvoie faux : le paquet n'est pas enregistré.
    /// </summary>
    public bool TryWrite(in PacketHeader header, ReadOnlySpan<byte> payload, TimeSpan timeout)
    {
        long record = RecordSize(payload.Length);
        if (record > _capacity / 2) return false;

        long deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        while (true)
        {
            long head = _head;
            long offset = head % _capacity;
            long contiguous = _capacity - offset;
            long padding = contiguous < record ? contiguous : 0;
            long used = head - Volatile.Read(ref _tail);

            if (used + padding + record <= _capacity)
            {
                if (padding > 0)
                {
                    *(int*)(_data + offset) = WrapMarker;
                    head += padding;
                    offset = 0;
                }
                byte* p = _data + offset;
                *(int*)p = payload.Length;
                header.Write(new Span<byte>(p + Alignment, PacketHeader.EncodedSize));
                payload.CopyTo(new Span<byte>(p + Alignment + PacketHeader.EncodedSize, payload.Length));
                Volatile.Write(ref _head, head + record);

                long usage = used + padding + record;
                if (usage > _peak) Interlocked.Exchange(ref _peak, usage);
                _available.Set();
                return true;
            }

            long remaining = deadline - Environment.TickCount64;
            if (remaining <= 0) return false;
            _released.WaitOne((int)Math.Min(remaining, 20));
        }
    }

    /// <summary>Remet au récepteur tout ce qui est disponible. Renvoie faux quand l'anneau est terminé et vide.</summary>
    public bool Drain(IPacketSink sink, TimeSpan wait)
    {
        if (Volatile.Read(ref _head) == _tail)
        {
            if (_completed && Volatile.Read(ref _head) == _tail) return false;
            _available.WaitOne(wait);
        }

        while (_tail != Volatile.Read(ref _head))
        {
            long offset = _tail % _capacity;
            byte* p = _data + offset;
            int size = *(int*)p;
            if (size == WrapMarker)
            {
                Volatile.Write(ref _tail, _tail + (_capacity - offset));
                continue;
            }

            try
            {
                PacketHeader.TryRead(new ReadOnlySpan<byte>(p + Alignment, PacketHeader.EncodedSize), out var header);
                sink.OnPacket(header, new ReadOnlySpan<byte>(p + Alignment + PacketHeader.EncodedSize, size));
            }
            finally
            {
                Volatile.Write(ref _tail, _tail + RecordSize(size));
                _released.Set();
            }
        }
        return true;
    }

    /// <summary>Signale qu'aucun paquet ne suivra. Le consommateur vide ce qui reste.</summary>
    public void Complete()
    {
        _completed = true;
        _available.Set();
    }

    /// <summary>À appeler une fois le producteur et le consommateur arrêtés.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        NativeMemory.Free(_data);
        _available.Dispose();
        _released.Dispose();
    }
}
