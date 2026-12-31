using Arx.Core.Util;

namespace Arx.Core.Audio;

/// <summary>Format unique de l'application : 48 kHz, stéréo entrelacée, en virgule flottante.</summary>
public static class AudioFormat
{
    public const int Rate = 48_000;
    public const int Channels = 2;

    /// <summary>Taille d'un bloc AAC, en échantillons par voie.</summary>
    public const int BlockFrames = 1024;

    public static long FramesFromTicks(long ticks) => (long)((Int128)ticks * Rate / Clock.TicksPerSecond);
    public static long TicksFromFrames(long frames) => (long)((Int128)frames * Clock.TicksPerSecond / Rate);

    /// <summary>De l'échantillon à la base de temps des paquets, sans arrondi pour un bloc entier.</summary>
    public static long MediaFromFrames(long frames) => frames * 15 / 8;
}

/// <summary>
/// Range les morceaux de son livrés par Windows à leur place exacte dans le temps. Les silences que
/// Windows ne livre pas sont comblés, et l'écart entre l'horloge de la carte son et celle du PC est
/// rattrapé un échantillon à la fois, de façon inaudible. Un seul fil.
/// </summary>
public sealed class AudioTimeline
{
    private const int Capacity = AudioFormat.Rate * 3;

    /// <summary>Un écart de 20 ms qui dure est une coupure. Isolé, c'est l'horodatage qui tremble sous la charge.</summary>
    private const int BreakFrames = 960;

    /// <summary>À partir de 100 ms, aucun doute : la source s'est tue ou a changé d'horloge.</summary>
    private const int SureBreakFrames = 4800;
    private const double CorrectAbove = 48;

    private readonly float[] _ring = new float[Capacity * AudioFormat.Channels];
    private float[] _stretched = [];
    private long _read;
    private long _next = long.MinValue;
    private double _error;

    public long Corrections { get; private set; }
    public long Breaks { get; private set; }

    /// <summary>Somme des sauts, en échantillons. Positive : la source a livré moins de son que prévu.</summary>
    public long Skipped { get; private set; }

    /// <summary>Échantillons reçus depuis le début.</summary>
    public long Delivered { get; private set; }

    /// <summary>Plus grand tremblement absorbé, en échantillons.</summary>
    public long WorstJitter { get; private set; }

    /// <param name="startFrame">Position du premier échantillon, ou nul pour continuer à la suite.</param>
    public void Write(long? startFrame, ReadOnlySpan<float> samples)
    {
        int frames = samples.Length / AudioFormat.Channels;
        if (frames == 0) return;
        Delivered += frames;
        if (_next == long.MinValue)
        {
            if (startFrame is null) return;
            _next = startFrame.Value;
        }

        if (startFrame is { } start)
        {
            long gap = start - _next;
            WorstJitter = Math.Max(WorstJitter, Math.Abs(gap) < SureBreakFrames ? Math.Abs(gap) : 0);
            _error += (gap - _error) * 0.05;
            if (Math.Abs(gap) > SureBreakFrames || (Math.Abs(_error) > BreakFrames && Math.Abs(gap) > BreakFrames))
            {
                Skipped += gap;
                _next = start;
                _error = 0;
                Breaks++;
            }
            else if (Math.Abs(_error) > CorrectAbove && frames > 2)
            {
                int change = Math.Sign(_error);
                samples = Stretch(samples, frames, frames + change);
                frames += change;
                _error -= change;
                Corrections++;
            }
        }
        Place(_next, samples, frames);
        _next += frames;
    }

    private ReadOnlySpan<float> Stretch(ReadOnlySpan<float> source, int from, int to)
    {
        int length = to * AudioFormat.Channels;
        if (_stretched.Length < length) _stretched = new float[length * 2];
        double step = (from - 1.0) / (to - 1);
        for (int i = 0; i < to; i++)
        {
            double position = i * step;
            int index = Math.Min((int)position, from - 2);
            float weight = (float)(position - index);
            for (int c = 0; c < AudioFormat.Channels; c++)
            {
                float a = source[index * AudioFormat.Channels + c], b = source[(index + 1) * AudioFormat.Channels + c];
                _stretched[i * AudioFormat.Channels + c] = a + (b - a) * weight;
            }
        }
        return _stretched.AsSpan(0, length);
    }

    private void Place(long start, ReadOnlySpan<float> samples, int frames)
    {
        long first = Math.Max(start, _read), last = Math.Min(start + frames, _read + Capacity);
        while (first < last)
        {
            int offset = (int)(first % Capacity);
            int count = (int)Math.Min(last - first, Capacity - offset);
            samples.Slice((int)(first - start) * AudioFormat.Channels, count * AudioFormat.Channels)
                .CopyTo(_ring.AsSpan(offset * AudioFormat.Channels));
            first += count;
        }
    }

    /// <summary>Extrait un morceau et l'oublie. Ce qui n'a jamais été livré est du silence.</summary>
    public void Read(long start, Span<float> target)
    {
        int frames = target.Length / AudioFormat.Channels;
        for (int done = 0; done < frames;)
        {
            int offset = (int)((start + done) % Capacity);
            int count = Math.Min(frames - done, Capacity - offset);
            var part = _ring.AsSpan(offset * AudioFormat.Channels, count * AudioFormat.Channels);
            part.CopyTo(target[(done * AudioFormat.Channels)..]);
            part.Clear();
            done += count;
        }
        _read = start + frames;
    }

    /// <summary>La source a changé : la suite se recale sur sa propre horloge.</summary>
    public void Restart()
    {
        _next = long.MinValue;
        _error = 0;
    }
}
