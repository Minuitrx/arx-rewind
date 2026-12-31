using Arx.Core.Config;
using Arx.Core.Util;
using Arx.Windows;
using Arx.Windows.Audio;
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
