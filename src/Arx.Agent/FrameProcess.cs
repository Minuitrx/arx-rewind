using System.Diagnostics;
using Arx.Core.Config;
using Arx.Core.Frames;
using Arx.Core.Util;
using Arx.Windows.Diagnostics;

namespace Arx.Agent;

/// <summary>
/// Fait tourner PresentMon pendant une partie. Il écoute les événements que Windows publie à chaque
/// image : rien n'entre dans le jeu. Keep est réservé au fil d'interface.
/// </summary>
internal sealed class FrameProcess(FrameStore store, string folder) : IDisposable
{
    private const int MaxFailures = 3;
    private static readonly long SilentFor = Clock.Seconds(20);
    private static readonly long KeepFor = Clock.Seconds(600);
    private readonly Lock _gate = new();
    private readonly List<Run> _runs = [];
    private readonly List<Task> _pending = [];
    private Run? _run;
    private uint _failedFor, _silentFor;
    private int _failures, _number;
    private volatile bool _closing;
    private bool _warned;

    /// <summary>Une partie mesurée : son programme, sa session de traçage et ses images.</summary>
    private sealed class Run(Process process, string session, FrameLog log, uint game, bool light)
    {
        public Process Process { get; } = process;
        public string Session { get; } = session;
        public FrameLog Log { get; } = log;
        public uint Game { get; } = game;
        public bool Light { get; } = light;
        public long StartedAt { get; } = Clock.Now;
        public Task Reading { get; set; } = Task.CompletedTask;
        public long StoppedAt { get; set; } = long.MaxValue;
    }

    /// <summary>Suit le jeu donné. Zéro : la capture change, on ne touche à rien.</summary>
    public void Keep(bool wanted, uint game)
    {
        Forget();
        if (wanted && !FrameTracing.Allowed)
        {
            if (!_warned) Log.Warn("fluidité", "Mesure demandée, mais Windows ne l'autorise pas encore pour ce compte.");
            _warned = true;
            wanted = false;
        }
        // Le suivi léger ne voit que Direct3D. Un jeu Vulkan ou OpenGL y reste muet : il lui faut le suivi complet.
        bool silent = _run is { Light: true, Log.Count: 0 } mute && Clock.Now - mute.StartedAt > SilentFor;
        if (silent)
        {
            _silentFor = _run!.Game;
            Log.Info("fluidité", "Aucune image Direct3D : passage au suivi complet, pour Vulkan et OpenGL.");
        }
        if (_run is { } current && (!wanted || silent || game != 0 && game != current.Game || current.Process.HasExited))
        {
            if (wanted && game == current.Game && current.Process.HasExited)
            {
                if (_failedFor != game) (_failedFor, _failures) = (game, 0);
                _failures++;
                Log.Warn("fluidité", $"PresentMon s'est arrêté (code {current.Process.ExitCode}), échec {_failures} sur {MaxFailures}.");
            }
            _run = null;
            _ = Task.Run(() => Stop(current));
        }
        if (!wanted || game == 0 || _run is not null || _failedFor == game && _failures >= MaxFailures) return;
        try
        {
            // Deux noms en alternance : l'arrêt d'une mesure ne peut pas couper la suivante.
            string session = $"ArxRewind-{_number % 2}";
            bool light = _silentFor != game;
            string[] tracking = light ? ["--no_track_display"] : [];
            var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "PresentMon.exe"),
                ["--process_id", game.ToString(), "--session_name", session, "--stop_existing_session", "--terminate_on_proc_exit",
                    "--output_stdout", "--v1_metrics", "--qpc_time", "--no_track_gpu", "--no_track_input", "--no_console_stats", .. tracking])
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            var log = new FrameLog(Path.Combine(folder, $"{_number++}.bin"));
            Process process;
            try { process = Process.Start(start)!; }
            catch { log.Dispose(); throw; }
            var run = new Run(process, session, log, game, light);
            run.Reading = Task.Factory.StartNew(() => Read(run), TaskCreationOptions.LongRunning);
            process.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) Log.Info("presentmon", e.Data.Trim()); };
            process.BeginErrorReadLine();
            lock (_gate) _runs.Add(run);
            _run = run;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Log.Warn("fluidité", $"Mesure impossible : {e.Message}");
            (_failedFor, _failures) = (game, MaxFailures);
        }
    }

    private static void Read(Run run)
    {
        var reader = new FrameReader();
        Action<Frame> add = run.Log.Add;
        var block = new byte[16384];
        try
        {
            var output = run.Process.StandardOutput.BaseStream;
            while (output.Read(block) is > 0 and var read) reader.Read(block.AsSpan(0, read), add);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
            Log.Warn("fluidité", $"Lecture interrompue : {e.Message}");
        }
    }

    /// <summary>Ferme la session de Windows : PresentMon rend ses dernières images, puis se termine.</summary>
    private static void Stop(Run run)
    {
        try
        {
            if (!run.Process.HasExited)
            {
                uint code = FrameTracing.Stop(run.Session);
                if (code != 0) Log.Warn("fluidité", $"Arrêt de la session {run.Session} : code {code}");
            }
            if (!run.Process.WaitForExit(4000))
            {
                Log.Warn("fluidité", "PresentMon ne s'arrête pas : il est fermé de force.");
                run.Process.Kill();
            }
            run.Reading.Wait(2000);
            Log.Info("fluidité", $"Mesure terminée : {run.Log.Count} images.");
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Warn("fluidité", $"Arrêt difficile : {e.Message}");
        }
        run.StoppedAt = Clock.Now;
    }

    /// <summary>Range avec un clip les images jouées pendant qu'il était filmé. Les dernières arrivent une ou deux secondes après.</summary>
    public void Attach(string key, DateTime startUtc, double seconds)
    {
        lock (_gate)
        {
            if (_runs.Count == 0) return;
            long start = Clock.Now + (startUtc - DateTime.UtcNow).Ticks, end = start + Clock.Seconds(seconds);
            _pending.RemoveAll(t => t.IsCompleted);
            _pending.Add(Task.Run(async () =>
            {
                try
                {
                    Run[] runs;
                    lock (_gate) runs = [.. _runs];
                    for (int i = 0; i < 30 && !_closing && runs[^1].StoppedAt == long.MaxValue && runs[^1].Log.Newest < end; i++) await Task.Delay(200);
                    var track = FrameTrack.From([.. runs.SelectMany(r => r.Log.Between(start, end + Clock.Seconds(1)))], start, seconds);
                    if (track.Times.Length == 0)
                    {
                        Log.Info("fluidité", $"Aucune image mesurée pour {key}");
                        return;
                    }
                    store.Save(key, track);
                    Log.Info("fluidité", $"{track.Times.Length} images, {track.Average:0} FPS en moyenne, 1 % bas {track.Low:0}, {track.Freezes.Count} freeze(s), pire image {track.Worst:0.0} ms : {key}");
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ObjectDisposedException)
                {
                    Log.Warn("fluidité", $"Mesure non gardée : {e.Message}");
                }
            }));
        }
    }

    /// <summary>Un clip peut encore être demandé un moment après la fin du jeu. Ensuite, ses images ne servent plus.</summary>
    private void Forget()
    {
        Run[] old;
        lock (_gate)
        {
            old = [.. _runs.Where(r => Clock.Now - r.StoppedAt > KeepFor)];
            _runs.RemoveAll(old.Contains);
        }
        foreach (var run in old) Close(run);
    }

    private static void Close(Run run)
    {
        run.Log.Dispose();
        run.Process.Dispose();
    }

    public void Dispose()
    {
        if (_run is { } last) Stop(last);
        _run = null;
        _closing = true;
        Task[] pending;
        lock (_gate) pending = [.. _pending];
        Task.WaitAll(pending, 5000);
        lock (_gate)
        {
            foreach (var run in _runs) Close(run);
            _runs.Clear();
        }
    }
}
