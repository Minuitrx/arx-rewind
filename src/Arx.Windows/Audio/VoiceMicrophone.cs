using Arx.Core.Audio;
using Arx.Core.Util;

namespace Arx.Windows.Audio;

/// <summary>Le micro en mono et en continu, pour la commande vocale. Rien n'est enregistré.</summary>
public sealed class VoiceMicrophone : IDisposable
{
    /// <summary>40 ms : assez court pour réagir vite, assez long pour ne presque rien coûter.</summary>
    public const int Block = 1920;

    private readonly AudioReader _reader;
    private readonly AudioTimeline _timeline = new();
    private readonly float[] _stereo = new float[Block * AudioFormat.Channels];
    private readonly float[] _mono = new float[Block];
    private long _read;

    public VoiceMicrophone(string? device)
    {
        _reader = AudioReader.OpenMicrophone(device);
        Origin = Clock.Now;
    }

    /// <summary>Instant du premier échantillon, sur l'horloge commune à tous les programmes.</summary>
    public long Origin { get; }

    /// <summary>Passe chaque bloc prêt à <paramref name="use"/>. Faux si le micro a disparu.</summary>
    public bool Pump(Action<float[]> use)
    {
        if (!_reader.Drain(_timeline, Origin)) return false;
        long ready = AudioFormat.FramesFromTicks(Clock.Now - Origin - Clock.Seconds(0.08));
        // Après une mise en veille, on repart du présent.
        if (ready - _read > AudioFormat.Rate * 2) return false;
        for (; _read + Block <= ready; _read += Block)
        {
            _timeline.Read(_read, _stereo);
            for (int i = 0; i < Block; i++) _mono[i] = (_stereo[2 * i] + _stereo[2 * i + 1]) / 2;
            use(_mono);
        }
        return true;
    }

    public void Dispose() => _reader.Dispose();
}
