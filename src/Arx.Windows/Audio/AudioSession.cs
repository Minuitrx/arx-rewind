using Arx.Core.Audio;
using Arx.Core.Config;
using Arx.Core.Input;
using Arx.Core.Replay;
using Arx.Core.Util;
using Arx.Media;
using TerraFX.Interop.Windows;

namespace Arx.Windows.Audio;

/// <summary>
/// Pistes de son d'une capture, sur un seul fil. Chaque piste existe du début à la fin, silencieuse si
/// sa source est absente : brancher un casque ou lancer Discord en pleine partie ne coupe pas le clip.
/// </summary>
internal sealed class AudioSession : IDisposable
{
    /// <summary>Retard de traitement : le temps que toutes les sources aient livré le même instant.</summary>
    private static readonly long Delay = Clock.Seconds(0.15);
    private static readonly long RetryInterval = Clock.Seconds(3);

    /// <summary>
    /// La capture par programme ne garde qu'environ 30 ms en attente, sans prévenir quand elle déborde :
    /// relever plus rarement perd du son.
    /// </summary>
    private const int PumpMs = 10;
    private const int MaxBehindFrames = AudioFormat.Rate * 2;
    private const int TrackBitrate = 160_000, VoiceBitrate = 96_000;

    private sealed class Source(AudioRole role)
    {
        public readonly AudioRole Role = role;
        public readonly AudioTimeline Timeline = new();
        public readonly float[] Block = new float[AudioFormat.BlockFrames * AudioFormat.Channels];
        public AudioReader? Reader;
        public AudioEncoder? Encoder;
        public long RetryAt;
        public long CheckAt;
        public uint Process;
        public string LastProblem = "";

        /// <summary>Vrai si cette source contient déjà tout le son du PC.</summary>
        public bool WholeSystem;
    }

    private readonly uint _gameProcess;
    private readonly long _origin;
    private readonly List<Source> _sources = [];
    private readonly AudioEncoder? _mixEncoder;
    private readonly float[] _mix = new float[AudioFormat.BlockFrames * AudioFormat.Channels];
    private readonly ManualResetEvent _stop = new(false);
    private readonly TalkGate _gate = new();
    private readonly Thread _thread;
    private NoiseReducer? _reducer;
    private volatile Settings _settings;
    private volatile bool _open;
    private long _block;

    /// <param name="gameProcess">0 pour capturer tout le son du PC, avec le bureau.</param>
    /// <param name="output">Appelé sur le fil du son.</param>
    public AudioSession(uint gameProcess, long originTicks, Settings settings, EncodedPacketHandler output)
    {
        _gameProcess = gameProcess;
        _origin = originTicks;
        _settings = settings;
        if (settings.GameAudio) _sources.Add(new Source(AudioRole.Game));
        if (settings.MicrophoneAudio) _sources.Add(new Source(AudioRole.Microphone));
        if (settings.ChatAudio && gameProcess != 0) _sources.Add(new Source(AudioRole.Chat));

        var streams = new List<StreamInfo>();
        byte next = 1;
        AudioEncoder Add(AudioRole role, int bitrate)
        {
            var encoder = new AudioEncoder(next++, bitrate, output);
            streams.Add(new StreamInfo
            {
                Kind = StreamKind.Audio, Codec = "aac", SampleRate = AudioFormat.Rate, Channels = AudioFormat.Channels, Role = role, ExtraData = encoder.ExtraData,
            });
            return encoder;
        }
        if (_sources.Count > 1) _mixEncoder = Add(AudioRole.Mix, TrackBitrate);
        foreach (var source in _sources) source.Encoder = Add(source.Role, source.Role == AudioRole.Game ? TrackBitrate : VoiceBitrate);
        Streams = [.. streams];
        _thread = new Thread(Run) { Name = "ARX son", IsBackground = true, Priority = ThreadPriority.AboveNormal };
        if (_sources.Count > 0) _thread.Start();
    }

    public StreamInfo[] Streams { get; }

    /// <summary>Applique gain, réduction de bruit, touche et micro choisis, sans couper la capture.</summary>
    public void Update(Settings settings) => _settings = settings;

    /// <summary>Laisse partir les paquets. Avant cela, le son est capté et attend.</summary>
    public void Open() => _open = true;

    private unsafe void Run()
    {
        Win32.CoInitializeEx(null, (uint)COINIT.COINIT_MULTITHREADED);
        uint task = 0;
        nint priority = NativeMethods.AvSetMmThreadCharacteristicsW("Audio", ref task);
        try
        {
            do Pump(Delay);
            while (!_stop.WaitOne(PumpMs));
            Pump(Clock.Seconds(0.02));
            _mixEncoder?.Flush();
            foreach (var source in _sources) source.Encoder!.Flush();
        }
        catch (Exception e)
        {
            Log.Error("son", "La capture du son s'est arrêtée : la suite du clip sera muette", e);
        }
        finally
        {
            foreach (var source in _sources)
            {
                Report(source);
                source.Reader?.Dispose();
            }
            if (priority != 0) NativeMethods.AvRevertMmThreadCharacteristics(priority);
            Win32.CoUninitialize();
        }
    }

    /// <summary>Santé d'une piste, pour comprendre à distance un son haché.</summary>
    private static void Report(Source source)
    {
        var line = source.Timeline;
        if (line.Delivered == 0) return;
        double received = 100.0 * line.Delivered / Math.Max(1, line.Delivered + Math.Max(0, line.Skipped));
        string text = $"{Label(source.Role)} : {received:0.0} % du son reçu, {line.Breaks} reprises ({line.Skipped / 48.0:+0;-0} ms au total), {source.Reader?.Gaps ?? 0} trous signalés par Windows, " +
                      $"{line.Corrections} corrections d'horloge, tremblement maximal {line.WorstJitter / 48.0:0} ms";
        // Une source qui se tait par moments est normale ; de petites coupures en série ne le sont pas.
        if (line.Breaks > 20 && received < 97) Log.Warn("son", text + ". Le son est sans doute haché.");
        else Log.Debug("son", text);
    }

    private void Pump(long delay)
    {
        var settings = _settings;
        foreach (var source in _sources) Collect(source, settings);
        if (Hotkey.TryParse(settings.PushToTalkKey, out var key)) _gate.Update(Clock.Now, (Win32.GetAsyncKeyState(key.Key) & 0x8000) != 0);
        if (!_open) return;

        long due = AudioFormat.FramesFromTicks(Clock.Now - delay - _origin);
        // Après une mise en veille, inutile de fabriquer des heures de silence.
        if (due - _block * AudioFormat.BlockFrames > MaxBehindFrames) _block = (due - AudioFormat.BlockFrames) / AudioFormat.BlockFrames;
        while ((_block + 1) * AudioFormat.BlockFrames <= due) Produce(_block++, settings);
    }

    private void Produce(long block, Settings settings)
    {
        long start = block * AudioFormat.BlockFrames;
        Array.Clear(_mix);
        bool wholeSystem = false;
        foreach (var source in _sources)
        {
            if (source.Role == AudioRole.Microphone) ReadMicrophone(source, start, settings);
            else source.Timeline.Read(start, source.Block);
            wholeSystem |= source.WholeSystem;
            // Le son du PC contient déjà Discord : l'ajouter le doublerait.
            if (!(source.Role == AudioRole.Chat && wholeSystem))
                for (int i = 0; i < _mix.Length; i++) _mix[i] += source.Block[i];
            source.Encoder!.Encode(source.Block, start);
        }
        if (_mixEncoder is null) return;
        AudioMath.SoftLimit(_mix);
        _mixEncoder.Encode(_mix, start);
    }

    private void ReadMicrophone(Source source, long start, Settings settings)
    {
        // Le filtre retarde le son : on lit d'autant plus loin.
        source.Timeline.Read(start + (settings.NoiseReduction ? NoiseReducer.Latency : 0), source.Block);
        if (settings.NoiseReduction) (_reducer ??= new NoiseReducer()).Process(source.Block);
        else _reducer = null;
        if (settings.MicrophoneGainDb != 0)
        {
            float gain = AudioMath.FromDecibels(settings.MicrophoneGainDb);
            for (int i = 0; i < source.Block.Length; i++) source.Block[i] *= gain;
        }
        AudioMath.SoftLimit(source.Block);
        if (settings.PushToTalkKey is null) return;
        long from = _origin + AudioFormat.TicksFromFrames(start);
        _gate.Apply(from, from + AudioFormat.TicksFromFrames(AudioFormat.BlockFrames), source.Block);
    }

    private void Collect(Source source, Settings settings)
    {
        long now = Clock.Now;
        if (source.Reader is { } reader)
        {
            bool lost = !reader.Drain(source.Timeline, _origin);
            if (!lost && now >= source.CheckAt)
            {
                source.CheckAt = now + RetryInterval;
                lost = HasMoved(source, reader, settings);
            }
            if (!lost) return;
            Log.Info("son", $"{Label(source.Role)} : source changée, reconnexion.");
            reader.Dispose();
            source.Reader = null;
            source.RetryAt = now;
        }
        if (now < source.RetryAt) return;
        source.RetryAt = now + RetryInterval;
        source.CheckAt = now + RetryInterval;
        try
        {
            source.Reader = Connect(source, settings);
            if (source.Reader is null) return;
            source.Timeline.Restart();
            source.LastProblem = "";
            Log.Info("son", $"{Label(source.Role)} : capté{(source.WholeSystem ? " (tout le son du PC)" : "")}.");
        }
        catch (Exception e) when (e is WindowsApiException or TimeoutException or UnauthorizedAccessException)
        {
            if (e.Message != source.LastProblem) Log.Warn("son", $"{Label(source.Role)} : {e.Message}. Nouvel essai régulier, la piste reste muette.");
            source.LastProblem = e.Message;
        }
    }

    private AudioReader? Connect(Source source, Settings settings)
    {
        switch (source.Role)
        {
            case AudioRole.Microphone:
                return AudioReader.OpenMicrophone(settings.MicrophoneDevice);
            case AudioRole.Chat:
                source.Process = ChatProcess.Find();
                return source.Process == 0 ? null : AudioReader.OpenProcess(source.Process);
            default:
                source.WholeSystem = _gameProcess == 0;
                if (source.WholeSystem) return AudioReader.OpenSystem();
                try
                {
                    return AudioReader.OpenProcess(_gameProcess);
                }
                catch (Exception e) when (e is WindowsApiException or TimeoutException)
                {
                    Log.Warn("son", $"Son du jeu seul indisponible ({e.Message}) : tout le son du PC est capté à la place.");
                    source.WholeSystem = true;
                    return AudioReader.OpenSystem();
                }
        }
    }

    private static bool HasMoved(Source source, AudioReader reader, Settings settings) => source.Role switch
    {
        AudioRole.Microphone => AudioDevices.Current(settings.MicrophoneDevice, microphone: true) is { Length: > 0 } id && id != reader.DeviceId,
        AudioRole.Chat => ChatProcess.Find() != source.Process,
        _ => source.WholeSystem && AudioDevices.Current(null, microphone: false) is { Length: > 0 } id && id != reader.DeviceId,
    };

    private static string Label(AudioRole role) => role switch
    {
        AudioRole.Game => "Jeu",
        AudioRole.Microphone => "Micro",
        _ => "Discord",
    };

    public void Dispose()
    {
        _stop.Set();
        if (_thread.IsAlive && !_thread.Join(TimeSpan.FromSeconds(8)))
        {
            Log.Error("son", "Le fil du son ne s'est pas arrêté à temps.");
            return; // ses encodeurs servent encore
        }
        _mixEncoder?.Dispose();
        foreach (var source in _sources) source.Encoder?.Dispose();
    }
}
