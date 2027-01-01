using System.Diagnostics;
using Arx.Core.Config;
using Arx.Core.Util;

namespace Arx.Agent;

/// <summary>
/// Lance ArxVoix pendant une partie et l'arrête aussitôt après. Hors partie, ou si la voix est
/// éteinte, ce programme n'existe pas : ni mémoire, ni micro ouvert. Fil d'interface seulement.
/// </summary>
internal sealed class VoiceProcess : IDisposable
{
    private const int MaxFailures = 3;
    private Process? _process;
    private (UiLanguage, UiLanguage, string?, string) _with;
    private int _failures;
    private long _startedAt;

    public bool IsRunning => _process is { HasExited: false };

    /// <summary>Met le programme dans l'état voulu. À rappeler régulièrement : il est relancé s'il est tombé.</summary>
    /// <returns>Faux s'il a échoué trop souvent.</returns>
    public bool Keep(bool wanted, Settings settings)
    {
        var with = (settings.VoiceLanguage, settings.Language, settings.MicrophoneDevice, string.Join('\n', settings.VoicePhrases));
        if (!wanted || with != _with) Stop();
        if (!wanted)
        {
            _failures = 0;
            return true;
        }
        if (_process is { } old)
        {
            if (!old.HasExited) return true;
            // Une chute après dix minutes d'écoute n'est pas une panne à répétition.
            _failures = Clock.Now - _startedAt > Clock.Seconds(600) ? 1 : _failures + 1;
            Log.Warn("voix", $"ArxVoix s'est arrêté (code {old.ExitCode}), échec {_failures} sur {MaxFailures}.");
            old.Dispose();
            _process = null;
        }
        if (_failures >= MaxFailures) return false;
        try
        {
            var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "ArxVoix.exe"), ["--agent", Environment.ProcessId.ToString()]) { UseShellExecute = false };
            start.Environment["OPENBLAS_NUM_THREADS"] = "1";
            _process = Process.Start(start);
            // Le jeu passe avant.
            if (_process is not null) _process.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Warn("voix", $"Lancement impossible : {e.Message}");
            _failures = MaxFailures;
            return false;
        }
        _with = with;
        _startedAt = Clock.Now;
        return true;
    }

    private void Stop()
    {
        if (_process is null) return;
        try
        {
            // Rien à sauvegarder : il n'écrit que son journal, ligne par ligne.
            if (!_process.HasExited) _process.Kill();
            _process.WaitForExit(2000);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Warn("voix", $"Arrêt difficile : {e.Message}");
        }
        _process.Dispose();
        _process = null;
    }

    public void Dispose() => Stop();
}
