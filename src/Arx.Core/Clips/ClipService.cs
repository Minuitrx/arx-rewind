using Arx.Core.Replay;
using Arx.Core.Util;

namespace Arx.Core.Clips;

/// <summary>Écrit un clip sur disque. L'implémentation réelle utilise FFmpeg.</summary>
public interface IClipWriter
{
    void Write(ClipContent content, string path);
}

/// <summary>Ce que le service de clips doit savoir de la capture en cours.</summary>
public interface IReplaySource
{
    ReplayBuffer? Buffer { get; }

    /// <summary>Vrai si de nouvelles images arrivent encore.</summary>
    bool IsLive { get; }

    /// <summary>Demande des images à pleine cadence pendant un instant, pour vider l'encodeur.</summary>
    void Hurry();
}

public enum ClipRequestResult { Accepted, Extended, NothingToClip }

public sealed record ClipSaved(string Path, string Game, DateTime StartUtc, double Seconds, TimeSpan Elapsed, bool Recovered, bool FallbackFolder);

public sealed record ClipOptions
{
    /// <summary>Deux appuis plus proches que cela donnent un seul clip, prolongé.</summary>
    public TimeSpan MergeWindow { get; init; } = TimeSpan.FromSeconds(1);
    public TimeSpan CatchUpTimeout { get; init; } = TimeSpan.FromSeconds(3);
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(2);
    public int AttemptsPerFolder { get; init; } = 2;
}

/// <summary>
/// Transforme chaque appui en clip. L'appui ne fait que réserver et mettre en file : il ne peut pas
/// être bloqué par une sauvegarde déjà en cours.
/// </summary>
public sealed class ClipService : IDisposable
{
    /// <summary>Au-delà, une reprise qui échoue est abandonnée pour ne pas occuper le disque sans fin.</summary>
    private const int MaxRecoveries = 5;

    private readonly IReplaySource _source;
    private readonly IClipWriter _writer;
    private readonly ClipJournal? _journal;
    private readonly Func<string> _clipsFolder;
    private readonly string _fallbackFolder;
    private readonly ClipOptions _options;
    private readonly object _gate = new();
    private readonly Queue<Request> _queue = new();
    private readonly Thread _worker;
    private Request? _open;
    private bool _stopping;
    private int _unfinished;

    public ClipService(IReplaySource source, IClipWriter writer, ClipJournal? journal, Func<string> clipsFolder,
        string fallbackFolder, ClipOptions? options = null)
    {
        _source = source;
        _writer = writer;
        _journal = journal;
        _clipsFolder = clipsFolder;
        _fallbackFolder = fallbackFolder;
        _options = options ?? new ClipOptions();
        _worker = new Thread(Work) { Name = "ARX clips", IsBackground = true, Priority = ThreadPriority.BelowNormal };
        _worker.Start();
    }

    public event Action<ClipSaved>? Saved;

    /// <summary>Échec définitif pour cette exécution. Vrai si la reprise est prévue au prochain lancement.</summary>
    public event Action<string, bool>? Failed;

    public ClipRequestResult RequestClip(long pressTicks, TimeSpan duration)
    {
        lock (_gate)
        {
            if (_open is { Closed: false } open && pressTicks - open.LastPressTicks <= _options.MergeWindow.Ticks)
            {
                open.LastPressTicks = Math.Max(open.LastPressTicks, pressTicks);
                if (open.FollowsLive) open.EndTicks = open.LastPressTicks;
                Log.Info("clip", "Appui rapproché : le clip en attente est prolongé.");
                _source.Hurry();
                return ClipRequestResult.Extended;
            }

            var buffer = _source.Buffer;
            if (buffer is null || buffer.LatestTicks == long.MinValue) return ClipRequestResult.NothingToClip;

            bool live = _source.IsLive;
            long end = live ? pressTicks : Math.Min(pressTicks, buffer.LatestTicks);
            long start = end - duration.Ticks;
            var request = new Request
            {
                Buffer = buffer,
                StartTicks = start,
                EndTicks = end,
                LastPressTicks = pressTicks,
                FollowsLive = live,
                Hold = buffer.HoldFrom(start),
            };
            _open = request;
            _queue.Enqueue(request);
            _unfinished++;
            _source.Hurry();
            Monitor.PulseAll(_gate);
            Log.Info("clip", $"Appui accepté : {duration.TotalSeconds:0} s demandées, {buffer.StoredSeconds:0.0} s en mémoire, " +
                             $"{_unfinished} sauvegarde(s) en file.");
            return ClipRequestResult.Accepted;
        }
    }

    /// <summary>Reprend les sauvegardes interrompues par un arrêt brutal. Bloquant.</summary>
    public void RecoverPending()
    {
        if (_journal is null) return;
        foreach (var pending in _journal.ReadAll())
        {
            using var lease = ClipJournal.OpenSegments(pending);
            Log.Info("clip", $"Reprise d'un clip interrompu ({pending.Game}, {pending.Segments.Length} segments).");
            if (lease.Slices.Count == 0)
            {
                Log.Warn("clip", "Aucun segment récupérable pour ce clip.");
                _journal.Complete(pending.Id);
                continue;
            }
            if (Save(lease, pending.StartTicks, pending.EndTicks, recovered: true) || pending.Attempts + 1 >= MaxRecoveries)
            {
                _journal.Complete(pending.Id);
                continue;
            }
            _journal.Write(pending with { Attempts = pending.Attempts + 1 });
            KeepFiles(lease);
        }
    }

    /// <summary>Attend la fin des sauvegardes en file. Renvoie faux si le délai expire.</summary>
    public bool WaitIdle(TimeSpan timeout)
    {
        long deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        lock (_gate)
        {
            while (_unfinished > 0)
            {
                long remaining = deadline - Environment.TickCount64;
                if (remaining <= 0) return false;
                Monitor.Wait(_gate, (int)Math.Min(remaining, int.MaxValue));
            }
            return true;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _stopping = true;
            Monitor.PulseAll(_gate);
        }
        _worker.Join(TimeSpan.FromSeconds(30));
    }

    private void Work()
    {
        while (true)
        {
            Request request;
            lock (_gate)
            {
                while (_queue.Count == 0)
                {
                    if (_stopping) return;
                    Monitor.Wait(_gate);
                }
                request = _queue.Dequeue();

                // Laisse une chance à un second appui de prolonger ce clip.
                while (!_stopping)
                {
                    long remaining = request.LastPressTicks + _options.MergeWindow.Ticks - Clock.Now;
                    if (remaining <= 0) break;
                    Monitor.Wait(_gate, (int)Math.Clamp(remaining / Clock.TicksPerMillisecond + 1, 1, 1000));
                }
                request.Closed = true;
            }

            try
            {
                Process(request);
            }
            catch (Exception e)
            {
                Log.Error("clip", "Sauvegarde interrompue par une erreur inattendue", e);
                Failed?.Invoke(e.Message, false);
            }
            finally
            {
                request.Hold.Dispose();
                lock (_gate)
                {
                    _unfinished--;
                    Monitor.PulseAll(_gate);
                }
            }
        }
    }

    private void Process(Request request)
    {
        if (request.FollowsLive && !request.Buffer.WaitUntil(request.EndTicks, _options.CatchUpTimeout))
            Log.Warn("clip", "La capture n'a pas atteint l'instant de l'appui : clip arrêté à la dernière image reçue.");

        using var lease = SameGame(request.Buffer.Lease(request.StartTicks, request.EndTicks));
        if (lease.Slices.Count == 0)
        {
            Log.Error("clip", "Aucune image disponible pour ce clip.");
            Failed?.Invoke("Aucune image disponible.", false);
            return;
        }

        var journalId = Journal(lease, request);
        bool saved = Save(lease, request.StartTicks, request.EndTicks, recovered: false);
        if (journalId is not { } id) return;
        if (saved)
        {
            _journal!.Complete(id);
        }
        else
        {
            KeepFiles(lease);
        }
    }

    /// <summary>Garde volontairement une référence : les fichiers doivent rester pour la reprise.</summary>
    private static void KeepFiles(ReplayLease lease)
    {
        foreach (var slice in lease.Slices)
            foreach (var segment in slice.Segments)
                segment.TryAddReference();
    }

    /// <summary>Un clip ne mélange jamais deux jeux : seules les portions du dernier jeu sont gardées.</summary>
    private static ReplayLease SameGame(ReplayLease lease)
    {
        if (lease.Slices.Count < 2) return lease;
        string game = lease.Slices[^1].Epoch.Game;
        var kept = lease.Slices.Where(s => s.Epoch.Game == game).ToList();
        foreach (var slice in lease.Slices.Where(s => s.Epoch.Game != game))
            foreach (var segment in slice.Segments)
                segment.RemoveReference();
        return new ReplayLease(kept);
    }

    private Guid? Journal(ReplayLease lease, Request request)
    {
        if (_journal is null) return null;
        var paths = lease.Slices.SelectMany(s => s.Segments).Select(s => s.FilePath).ToArray();
        if (paths.Any(p => p is null)) return null;
        var id = Guid.NewGuid();
        try
        {
            _journal.Write(new PendingClip
            {
                Id = id,
                Game = lease.Slices[^1].Epoch.Game,
                StartTicks = request.StartTicks,
                EndTicks = request.EndTicks,
                Segments = paths!,
            });
            return id;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warn("clip", $"Demande non journalisée : {e.Message}");
            return null;
        }
    }

    private bool Save(ReplayLease lease, long startTicks, long endTicks, bool recovered)
    {
        var contents = lease.Slices
            .Select(s => ClipReader.Open(s, startTicks, endTicks))
            .OfType<ClipContent>()
            .ToList();
        if (contents.Count == 0)
        {
            Log.Error("clip", "Aucune image clé dans l'intervalle demandé.");
            Failed?.Invoke("Aucune image clé disponible.", false);
            return true;
        }

        bool allSaved = true;
        for (int i = 0; i < contents.Count; i++) allSaved &= SaveOne(contents[i], i + 1, contents.Count, recovered);
        return allSaved;
    }

    private bool SaveOne(ClipContent content, int part, int parts, bool recovered)
    {
        long started = Clock.Now;
        string lastError = "";
        foreach (string root in new[] { _clipsFolder(), _fallbackFolder })
        {
            for (int attempt = 1; attempt <= _options.AttemptsPerFolder; attempt++)
            {
                string? temporary = null;
                ClipSaved saved;
                try
                {
                    Directory.CreateDirectory(ClipNaming.FolderFor(root, content.Epoch.Game));
                    var local = content.StartUtc.AddSeconds(content.Seconds).ToLocalTime();
                    string path = ClipNaming.BuildPath(root, content.Epoch.Game, local, CaptureKind.Clip, part, parts);
                    temporary = path + ".partiel";
                    _writer.Write(content, temporary);
                    File.Move(temporary, path);

                    saved = new ClipSaved(path, content.Epoch.Game, content.StartUtc, content.Seconds,
                        TimeSpan.FromTicks(Clock.Now - started), recovered, root == _fallbackFolder);
                }
                catch (Exception e)
                {
                    lastError = e.Message;
                    Log.Error("clip", $"Écriture impossible dans {root}, essai {attempt}", e);
                    if (temporary is not null) TryDelete(temporary);
                    if (attempt < _options.AttemptsPerFolder) Thread.Sleep(_options.RetryDelay);
                    continue;
                }

                Log.Info("clip", $"Clip enregistré : {saved.Path} ({saved.Seconds:0.0} s, écrit en {saved.Elapsed.TotalMilliseconds:0} ms).");
                Saved?.Invoke(saved);
                return true;
            }
        }
        Failed?.Invoke(lastError, _journal is not null);
        return false;
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private sealed class Request
    {
        public required ReplayBuffer Buffer { get; init; }
        public required long StartTicks { get; init; }
        public required long EndTicks { get; set; }
        public required long LastPressTicks { get; set; }
        public required bool FollowsLive { get; init; }
        public required IDisposable Hold { get; init; }
        public bool Closed { get; set; }
    }
}
