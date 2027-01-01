using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Arx.Core.Clips;
using Arx.Core.Config;
using Arx.Core.Library;
using Arx.Core.Speech;
using Arx.Core.Util;

namespace Arx.Studio;

/// <summary>Transcrit des fichiers un par un. Le fermer rend toute sa mémoire.</summary>
internal interface ISpeechEngine : IDisposable
{
    Task<SpeechAnswer> ReadAsync(string path, CancellationToken cancel);
}

/// <summary>ArxTexte, le programme de transcription.</summary>
internal sealed class SpeechProcess : ISpeechEngine
{
    private readonly Process _process;

    public SpeechProcess(string program, string model, string ffmpeg)
    {
        var text = new UTF8Encoding(false);
        _process = Process.Start(new ProcessStartInfo(program, [model, ffmpeg])
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = text, StandardOutputEncoding = text, StandardErrorEncoding = text,
        }) ?? throw new InvalidOperationException("ArxTexte n'a pas démarré.");
        _process.ErrorDataReceived += (_, e) => { if (e.Data is { Length: > 0 }) Log.Debug("parole", e.Data); };
        _process.BeginErrorReadLine();
    }

    public async Task<SpeechAnswer> ReadAsync(string path, CancellationToken cancel)
    {
        await _process.StandardInput.WriteLineAsync(path.AsMemory(), cancel);
        await _process.StandardInput.FlushAsync(cancel);
        string line = await _process.StandardOutput.ReadLineAsync(cancel) ?? throw new IOException("ArxTexte s'est arrêté.");
        return JsonSerializer.Deserialize(line, SpeechJson.Default.SpeechAnswer) ?? throw new InvalidDataException("Réponse vide d'ArxTexte.");
    }

    public void Dispose()
    {
        try { if (!_process.HasExited) _process.Kill(entireProcessTree: true); }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        _process.Dispose();
    }
}

internal enum SpeechState { Absent, Installing, Idle, Working, Waiting }

/// <summary>
/// Recherche par la parole : installe le modèle, puis transcrit les clips tant que la fenêtre est ouverte et
/// qu'aucun jeu ne tourne. Si une partie commence, tout s'arrête aussitôt. Tout se passe sur le fil de l'interface.
/// </summary>
internal sealed class SpeechService(ISystemServices services, FFmpegTool tool) : IDisposable
{
    private readonly SpeechModel _model = new(AppPaths.SpeechModel, SpeechModelSource.Parakeet);
    private readonly List<ClipFile> _pending = [];
    private readonly HashSet<string> _failed = [];
    private readonly CancellationTokenSource _closed = new();
    private CancellationTokenSource? _install;
    private bool _pumping, _waiting;

    public TranscriptStore Transcripts { get; } = new(AppPaths.Transcripts);

    /// <summary>L'état ou l'avancement a changé.</summary>
    public event Action? Changed;

    /// <summary>Ce clip vient d'être transcrit.</summary>
    public event Action<string>? Transcribed;

    public bool IsReady => services.SpeechReady ?? _model.IsReady;
    public long DownloadBytes => _model.Source.Bytes;
    public int Pending => _pending.Count;
    public (SpeechModelStep Step, double Done) Installation { get; private set; }
    public SpeechState State => _install is not null ? SpeechState.Installing : !IsReady ? SpeechState.Absent : _waiting ? SpeechState.Waiting : _pumping ? SpeechState.Working : SpeechState.Idle;

    /// <summary>Télécharge le modèle. Rend faux si la personne a annulé.</summary>
    public async Task<bool> InstallAsync()
    {
        if (_install is not null) return false;
        using var cancel = _install = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
        try
        {
            Installation = (SpeechModelStep.Download, 0);
            Changed?.Invoke();
            int shown = -1;
            var progress = new Progress<(SpeechModelStep Step, double Done)>(p =>
            {
                int percent = (int)p.Step * 1000 + (int)(p.Done * 100);
                if (percent == shown || _install != cancel) return;
                shown = percent;
                Installation = p;
                Changed?.Invoke();
            });
            using var client = new HttpClient();
            client.DefaultRequestHeaders.UserAgent.ParseAdd("ArxRewind");
            await Task.Run(() => _model.InstallAsync(client, progress, cancel.Token));
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        finally
        {
            _install = null;
            Changed?.Invoke();
        }
    }

    public void CancelInstall() => _install?.Cancel();

    public void Remove()
    {
        _pending.Clear();
        _model.Remove();
        Transcripts.Clear();
        Changed?.Invoke();
    }

    /// <summary>Met en attente les clips jamais transcrits, du plus récent au plus ancien.</summary>
    public void Queue(IEnumerable<ClipFile> files)
    {
        if (!IsReady) return;
        foreach (var file in files)
            if (file.Kind != CaptureKind.Screenshot && !_failed.Contains(file.Key) && _pending.All(p => p.Key != file.Key) && Transcripts.Get(file.Key) is null) _pending.Add(file);
        Pump();
    }

    /// <summary>Ce clip passe devant les autres.</summary>
    public void First(ClipFile file)
    {
        _failed.Remove(file.Key);
        _pending.RemoveAll(p => p.Key == file.Key);
        _pending.Insert(0, file);
        Pump();
    }

    private async void Pump()
    {
        if (_pumping || _pending.Count == 0) return;
        _pumping = true;
        ISpeechEngine? engine = null;
        try
        {
            while (_pending.Count > 0 && IsReady && !_closed.IsCancellationRequested)
            {
                if (services.GameRunning)
                {
                    engine?.Dispose();
                    engine = null;
                    if (!_waiting)
                    {
                        _waiting = true;
                        Changed?.Invoke();
                    }
                    await Task.Delay(TimeSpan.FromSeconds(services.SpeechPollSeconds), _closed.Token);
                    continue;
                }
                _waiting = false;
                Changed?.Invoke();
                var file = _pending[0];
                if (!File.Exists(file.Path))
                {
                    _pending.Remove(file);
                    continue;
                }
                try
                {
                    engine ??= services.OpenSpeech(_model.Folder, tool.Folder);
                    if (await ReadUnlessPlayingAsync(engine, file.Path) is not { } answer) continue;
                    _pending.Remove(file);
                    if (answer.Words is { } words)
                    {
                        Transcripts.Save(file.Key, new Transcript { Words = words });
                        Log.Info("parole", $"{file.Key} : {words.Length} mot(s)");
                        Transcribed?.Invoke(file.Key);
                    }
                    else
                    {
                        _failed.Add(file.Key);
                        Log.Warn("parole", $"{file.Key} : {answer.Error}");
                    }
                }
                catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException or JsonException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
                {
                    // Un fichier qui fait tomber le moteur est mis de côté jusqu'à la prochaine ouverture.
                    Log.Error("parole", $"Transcription impossible : {file.Key}", e);
                    _failed.Add(file.Key);
                    _pending.Remove(file);
                    engine?.Dispose();
                    engine = null;
                }
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            engine?.Dispose();
            _pumping = _waiting = false;
            if (!_closed.IsCancellationRequested) Changed?.Invoke();
        }
    }

    /// <summary>Nul si une partie a commencé entre-temps : le clip reste en attente.</summary>
    private async Task<SpeechAnswer?> ReadUnlessPlayingAsync(ISpeechEngine engine, string path)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
        var reading = engine.ReadAsync(path, stop.Token);
        while (await Task.WhenAny(reading, Task.Delay(TimeSpan.FromSeconds(services.SpeechPollSeconds), stop.Token)) != reading)
        {
            _closed.Token.ThrowIfCancellationRequested();
            if (!services.GameRunning) continue;
            stop.Cancel();
            engine.Dispose();
            try { await reading; }
            catch (Exception e) when (e is OperationCanceledException or IOException or InvalidOperationException or InvalidDataException or JsonException) { }
            return null;
        }
        var answer = await reading;
        stop.Cancel();
        return answer;
    }

    public void Dispose()
    {
        _closed.Cancel();
        CancelInstall();
    }
}
