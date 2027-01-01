using System.Diagnostics;
using Arx.Core.Config;
using Arx.Core.Shield;
using Arx.Core.Util;
using Arx.Windows;
using Arx.Windows.Audio;
using Arx.Windows.Ocr;
using Arx.Windows.Shell;

namespace Arx.Studio;

internal sealed class WindowsServices : ISystemServices
{
    public bool SystemIsFrench => WindowsIntegration.SystemIsFrench;
    public void NotifyAgent() => AgentWindow.Send(AgentCommand.Reload);
    public IMicrophoneMeter? OpenMeter(Settings settings) => new Meter(settings);
    public IAudioOutput OpenAudio() => new Output();
    public bool Recycle(string path) => FolderDialogs.Recycle(path);
    public void Reveal(string path) => FolderDialogs.Reveal(path);
    public bool Motion => WindowsIntegration.AnimationsEnabled;
    public bool ExportLogs() => AgentWindow.Send(AgentCommand.ExportLogs);
    public bool OpenMeasure() => AgentWindow.Send(AgentCommand.Measure);
    public bool GameRunning => AgentWindow.IsPlaying();
    public bool CanMeasureFrames => Arx.Windows.Diagnostics.FrameTracing.Allowed;

    public async Task<bool> AllowFramesAsync(bool allow)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "ArxRewind.exe"),
                [allow ? "--autoriser-fps" : "--retirer-fps", Arx.Windows.Diagnostics.FrameTracing.CurrentUser]) { UseShellExecute = true, Verb = "runas" });
            if (process is null) return false;
            await process.WaitForExitAsync();
            Log.Info("fluidité", $"Autorisation {(allow ? "demandée" : "retirée")} : code {process.ExitCode}");
            return process.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            // 1223 : la personne a répondu non à Windows.
            Log.Info("fluidité", $"Autorisation refusée : {e.Message}");
            return false;
        }
    }

    public ITextReader? OpenTextReader() => SystemTextReader.TryOpen();

    public async Task<string[]?> UnknownVoiceWordsAsync(string[] words)
    {
        string output = Path.Combine(AppPaths.Work, $"mots-{Guid.NewGuid():N}.txt");
        try
        {
            Directory.CreateDirectory(AppPaths.Work);
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            using var process = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "ArxVoix.exe"), ["--mots", output, .. words]) { UseShellExecute = false });
            if (process is null) return null;
            await process.WaitForExitAsync(limit.Token);
            return File.Exists(output) ? await File.ReadAllLinesAsync(output) : null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            Log.Warn("voix", $"Vérification des mots impossible : {e.Message}");
            return null;
        }
        finally
        {
            try { File.Delete(output); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    public IReadOnlyList<(string Id, string Name)> Microphones()
    {
        try
        {
            return [.. AudioDevices.Microphones().Select(m => (m.Id, m.Name))];
        }
        catch (WindowsApiException e)
        {
            Log.Warn("micro", e.Message);
            return [];
        }
    }

    private sealed class Meter(Settings settings) : IMicrophoneMeter
    {
        private readonly MicrophoneMeter _meter = new(settings);
        public double Level => _meter.Level;
        public string? Problem => _meter.Problem;
        public void Update(Settings settings) => _meter.Update(settings);
        public void Dispose() => _meter.Dispose();
    }

    /// <summary>Ouvre la carte son sur le fil qui l'alimente. Sans sortie audio, l'image défile quand même.</summary>
    private sealed class Output : IAudioOutput
    {
        private volatile AudioPlayer? _player;
        private volatile SilentOutput? _silent;

        public double PlayedSeconds => _silent?.PlayedSeconds ?? _player?.PlayedSeconds ?? 0;

        public void Write(ReadOnlySpan<float> stereo, CancellationToken cancel)
        {
            if (_silent is null)
            {
                try
                {
                    (_player ??= new AudioPlayer()).Write(stereo, cancel);
                    return;
                }
                catch (WindowsApiException e)
                {
                    Log.Warn("aperçu", $"Lecture muette : {e.Message}");
                    _silent = new SilentOutput(_player?.PlayedSeconds ?? 0);
                }
            }
            _silent.Write(stereo, cancel);
        }

        public void Dispose() => _player?.Dispose();
    }
}
