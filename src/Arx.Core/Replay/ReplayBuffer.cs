using Arx.Core.Util;

namespace Arx.Core.Replay;

/// <summary>Une portion continue d'une même époque, dont les segments sont verrouillés.</summary>
public sealed class ReplaySlice(EpochInfo epoch, IReadOnlyList<Segment> segments)
{
    public EpochInfo Epoch { get; } = epoch;
    public IReadOnlyList<Segment> Segments { get; } = segments;
}

/// <summary>Ensemble de segments réservés à une sauvegarde. À libérer après usage.</summary>
public sealed class ReplayLease(IReadOnlyList<ReplaySlice> slices) : IDisposable
{
    private bool _disposed;

    public IReadOnlyList<ReplaySlice> Slices { get; } = slices;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var slice in Slices)
            foreach (var segment in slice.Segments)
                segment.RemoveReference();
    }
}

/// <summary>
/// Les dernières secondes de jeu, sous forme de segments. L'écriture vient d'un seul fil,
/// les réservations et les réglages de n'importe lequel.
/// </summary>
public sealed class ReplayBuffer : IPacketSink, IDisposable
{
    /// <summary>Durée visée d'un segment, coupé à la première image clé qui suit.</summary>
    public static readonly long SegmentLength = MediaTime.Rate * 4;

    /// <summary>Marge gardée en plus : un appui traité avec retard trouve encore son début.</summary>
    private static readonly long EvictionMargin = Clock.Seconds(2);

    /// <summary>Retard maximal du son sur l'image. Il se trouve alors dans le segment suivant.</summary>
    private static readonly long AudioDelay = Clock.Seconds(1);

    private readonly object _gate = new();
    private readonly LinkedList<Segment> _segments = [];
    private readonly List<Hold> _holds = [];
    private readonly Func<ISegmentStorage> _fallbackFactory;
    private readonly long _fallbackDurationTicks;
    private ISegmentStorage _storage;
    private EpochInfo? _epoch;
    private Segment? _current;
    private long _durationTicks;
    private long _latestTicks = long.MinValue;
    private long[] _streamEnds = [];
    private bool _usingFallback;
    private bool _waitingForKey;
    private bool _disposed;
    private bool _released;

    public ReplayBuffer(ISegmentStorage storage, TimeSpan duration, Func<ISegmentStorage>? fallbackFactory = null,
        TimeSpan? fallbackDuration = null)
    {
        _storage = storage;
        _durationTicks = duration.Ticks;
        _fallbackFactory = fallbackFactory ?? (() => new MemorySegmentStorage());
        _fallbackDurationTicks = (fallbackDuration ?? TimeSpan.FromSeconds(60)).Ticks;
    }

    /// <summary>Le disque a refusé une écriture : le buffer continue en mémoire, plus court.</summary>
    public event Action<Exception>? StorageFailed;

    public bool UsingFallback { get { lock (_gate) return _usingFallback; } }
    public string StorageDescription { get { lock (_gate) return _storage.Description; } }

    public TimeSpan Duration
    {
        get { lock (_gate) return TimeSpan.FromTicks(EffectiveDuration); }
        set { lock (_gate) { _durationTicks = value.Ticks; Evict(); } }
    }

    private long EffectiveDuration => _usingFallback ? Math.Min(_durationTicks, _fallbackDurationTicks) : _durationTicks;

    /// <summary>Instant de la dernière image enregistrée, ou <see cref="long.MinValue"/>.</summary>
    public long LatestTicks { get { lock (_gate) return _latestTicks; } }

    public long StoredBytes { get { lock (_gate) return _segments.Sum(s => s.Length); } }

    public double StoredSeconds
    {
        get
        {
            lock (_gate)
            {
                var first = _segments.FirstOrDefault(s => !s.IsEmpty);
                return first is null ? 0 : Clock.ToSeconds(_latestTicks - first.StartTicks);
            }
        }
    }

    public void BeginEpoch(EpochInfo epoch)
    {
        lock (_gate)
        {
            if (_disposed) return;
            SealCurrent();
            _epoch = epoch;
            _streamEnds = new long[epoch.Streams.Length];
            Array.Fill(_streamEnds, long.MinValue);
            _waitingForKey = true;
        }
    }

    public void EndEpoch()
    {
        lock (_gate)
        {
            SealCurrent();
            _epoch = null;
            Monitor.PulseAll(_gate);
        }
    }

    public void OnPacket(in PacketHeader header, ReadOnlySpan<byte> payload)
    {
        Exception? failure = null;
        lock (_gate)
        {
            if (_epoch is null) return;
            if ((header.Flags & PacketFlags.AfterGap) != 0) MarkDiscontinuity();
            bool videoKey = header.IsKey && _epoch.Streams[header.Stream].Kind == StreamKind.Video;
            if (_waitingForKey && !videoKey) return;
            _waitingForKey = false;

            try
            {
                Store(header, payload, videoKey);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && !_usingFallback)
            {
                failure = e;
                SwitchToFallback();
                // La suite d'images reprend à la prochaine image clé, sauf si c'en est déjà une.
                if (videoKey) Store(header, payload, videoKey);
                else _waitingForKey = true;
            }

            long end = _epoch.OriginTicks + MediaTime.ToTicks(header.Pts + header.Duration);
            _streamEnds[header.Stream] = Math.Max(_streamEnds[header.Stream], end);
            if (_epoch.Streams[header.Stream].Kind == StreamKind.Video) _latestTicks = Math.Max(_latestTicks, end);
            Evict();
            Monitor.PulseAll(_gate);
        }
        if (failure is not null) StorageFailed?.Invoke(failure);
    }

    /// <summary>Un paquet n'a pas pu être transmis : ce qui suit est illisible jusqu'à la prochaine image clé.</summary>
    public void MarkDiscontinuity()
    {
        lock (_gate)
        {
            SealCurrent();
            _waitingForKey = true;
        }
    }

    private void Store(in PacketHeader header, ReadOnlySpan<byte> payload, bool videoKey)
    {
        if (_current is null || (videoKey && header.Pts - _current.StartPts >= SegmentLength))
        {
            SealCurrent();
            _current = _storage.Create(_epoch!);
            _segments.AddLast(_current);
        }
        _current.Append(header, payload);
    }

    private void SealCurrent()
    {
        var segment = _current;
        _current = null;
        if (segment is null) return;
        try
        {
            segment.Seal();
        }
        catch (IOException e)
        {
            Log.Warn("buffer", $"Fin de segment non écrite : {e.Message}");
        }
    }

    private void SwitchToFallback()
    {
        _current = null;
        _usingFallback = true;
        // L'ancien stockage n'est pas libéré : ses segments restent utilisables.
        _storage = _fallbackFactory();
    }

    private void Evict()
    {
        if (_latestTicks == long.MinValue) return;
        long limit = _latestTicks - EffectiveDuration - EvictionMargin;
        foreach (var hold in _holds) limit = Math.Min(limit, hold.FromTicks);

        // Un segment n'est oublié que si le suivant couvre déjà le début demandé.
        while (_segments.First is { Next: { } next } first && first.Value != _current &&
               !next.Value.IsEmpty && next.Value.StartTicks <= limit)
        {
            _segments.RemoveFirst();
            first.Value.RemoveReference();
        }
    }

    /// <summary>Empêche l'oubli de tout ce qui suit cet instant, jusqu'à la libération.</summary>
    public IDisposable HoldFrom(long fromTicks)
    {
        lock (_gate)
        {
            var hold = new Hold(this, fromTicks);
            _holds.Add(hold);
            return hold;
        }
    }

    /// <summary>
    /// Attend que l'image et toutes les pistes de son aient dépassé un instant. Renvoie faux si la capture s'arrête
    /// ou si le délai expire avant : ce qui existe reste utilisable.
    /// </summary>
    public bool WaitUntil(long ticks, TimeSpan timeout)
    {
        long deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        lock (_gate)
        {
            while (_epoch is null || _streamEnds.Min() < ticks)
            {
                if (_epoch is null) return _latestTicks >= ticks;
                long remaining = deadline - Environment.TickCount64;
                if (remaining <= 0) return false;
                Monitor.Wait(_gate, (int)remaining);
            }
            return true;
        }
    }

    /// <summary>Réserve les segments qui couvrent un intervalle, regroupés par époque.</summary>
    public ReplayLease Lease(long fromTicks, long toTicks)
    {
        var slices = new List<ReplaySlice>();
        lock (_gate)
        {
            List<Segment>? group = null;
            foreach (var segment in _segments)
            {
                if (segment.IsEmpty || segment.EndTicks <= fromTicks) continue;
                if (segment.StartTicks >= toTicks && !HoldsLateAudio(segment, group, toTicks)) continue;
                if (!segment.TryAddReference()) continue;
                if (group is null || group[0].Epoch.Id != segment.Epoch.Id)
                {
                    group = [];
                    slices.Add(new ReplaySlice(segment.Epoch, group));
                }
                group.Add(segment);
            }
        }
        return new ReplayLease(slices);
    }

    private static bool HoldsLateAudio(Segment segment, List<Segment>? group, long toTicks) =>
        group is not null && group[0].Epoch.Id == segment.Epoch.Id && segment.Epoch.Streams.Length > 1 &&
        segment.StartTicks < toTicks + AudioDelay;

    /// <summary>Oublie tout. Les sauvegardes en cours gardent leurs segments.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            SealCurrent();
            foreach (var segment in _segments) segment.RemoveReference();
            _segments.Clear();
            _latestTicks = long.MinValue;
            _waitingForKey = true;
        }
    }

    /// <summary>
    /// N'accepte plus d'images. Les segments ne partent qu'une fois les réservations rendues :
    /// un appui accepté juste avant garde ses images.
    /// </summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            SealCurrent();
            _epoch = null;
            Monitor.PulseAll(_gate);
            ReleaseIfUnused();
        }
    }

    private void ReleaseIfUnused()
    {
        if (!_disposed || _released || _holds.Count > 0) return;
        _released = true;
        Clear();
        _storage.Dispose();
    }

    private sealed class Hold(ReplayBuffer owner, long fromTicks) : IDisposable
    {
        public long FromTicks { get; } = fromTicks;

        public void Dispose()
        {
            lock (owner._gate)
            {
                if (!owner._holds.Remove(this)) return;
                owner.Evict();
                owner.ReleaseIfUnused();
            }
        }
    }
}
