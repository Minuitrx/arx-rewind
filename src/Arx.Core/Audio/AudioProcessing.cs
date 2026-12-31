using Arx.Core.Util;

namespace Arx.Core.Audio;

public static class AudioMath
{
    public static float FromDecibels(double decibels) => (float)Math.Pow(10, decibels / 20);

    public static double ToDecibels(double amplitude) => 20 * Math.Log10(Math.Max(amplitude, 1e-6));

    public static float Peak(ReadOnlySpan<float> samples)
    {
        float peak = 0;
        foreach (float s in samples) peak = Math.Max(peak, Math.Abs(s));
        return peak;
    }

    /// <summary>
    /// Limiteur doux : rien ne change sous 80 % du maximum, au-delà le signal est arrondi au lieu de
    /// saturer. Indispensable dès que plusieurs sources s'additionnent.
    /// </summary>
    public static void SoftLimit(Span<float> samples)
    {
        const float knee = 0.8f;
        for (int i = 0; i < samples.Length; i++)
        {
            float magnitude = Math.Abs(samples[i]);
            if (magnitude <= knee) continue;
            float over = (magnitude - knee) / (1 - knee);
            samples[i] = Math.Sign(samples[i]) * (knee + (1 - knee) * MathF.Tanh(over));
        }
    }
}

/// <summary>
/// Appuyer pour parler. L'état de la touche est relevé au fil du temps, puis appliqué aux blocs de son
/// traités un peu plus tard : le début du premier mot n'est pas coupé.
/// </summary>
public sealed class TalkGate
{
    private static readonly long Before = Clock.Seconds(0.08);
    private static readonly long After = Clock.Seconds(0.25);
    private const int RampFrames = 240;
    private readonly List<(long From, long To)> _held = [];
    private bool _down;
    private float _gain;

    public void Update(long now, bool held)
    {
        if (held)
        {
            if (_down) _held[^1] = (_held[^1].From, now);
            else _held.Add((now, now));
        }
        _down = held;
        while (_held.Count > 1 && _held[0].To < now - Clock.Seconds(5)) _held.RemoveAt(0);
    }

    /// <summary>Coupe ou laisse passer un bloc, avec un fondu de 5 ms pour éviter les claquements.</summary>
    public void Apply(long blockStart, long blockEnd, Span<float> samples)
    {
        bool open = _held.Any(h => blockEnd >= h.From - Before && blockStart <= h.To + After);
        float target = open ? 1 : 0;
        for (int i = 0; i < samples.Length; i += AudioFormat.Channels)
        {
            _gain = target > _gain ? Math.Min(target, _gain + 1f / RampFrames) : Math.Max(target, _gain - 1f / RampFrames);
            for (int c = 0; c < AudioFormat.Channels; c++) samples[i + c] *= _gain;
        }
    }
}

/// <summary>
/// Réduction de bruit constant (ventilateur, souffle, ronflement) par filtre de Wiener. Le bruit est
/// estimé en continu dans les creux de la voix. Les bruits brefs, comme un clavier, passent.
/// </summary>
public sealed class NoiseReducer
{
    private const int Size = 512, Hop = Size / 2, Bins = Size / 2 + 1;
    private const int WindowFrames = 140; // environ 0,75 s, deux fenêtres glissantes
    private const float Floor = 0.12f;    // -18 dB : un reste de bruit régulier vaut mieux qu'un silence artificiel
    private const float NoiseBias = 1.9f;

    private readonly float[] _window = new float[Size];
    private readonly float[] _input = new float[Size];
    private readonly float[] _overlap = new float[Size];
    private readonly float[] _re = new float[Size], _im = new float[Size];
    private readonly float[] _power = new float[Bins], _minimum = new float[Bins], _candidate = new float[Bins];
    private readonly float[] _previousClean = new float[Bins], _gains = new float[Bins];
    private readonly Queue<float> _ready = new(Size * 4);
    private int _filled;
    private int _frame;

    /// <summary>Retard ajouté, en échantillons. L'appelant lit d'autant plus loin pour rester synchronisé.</summary>
    public const int Latency = Size;

    public NoiseReducer()
    {
        for (int i = 0; i < Size; i++) _window[i] = MathF.Sin(MathF.PI * (i + 0.5f) / Size);
        Array.Fill(_minimum, float.MaxValue);
        Array.Fill(_candidate, float.MaxValue);
        for (int i = 0; i < Size; i++) _ready.Enqueue(0);
        _filled = Hop;
    }

    /// <summary>Traite un signal stéréo identique sur les deux voies, sur place.</summary>
    public void Process(Span<float> stereo)
    {
        for (int i = 0; i < stereo.Length; i += 2)
        {
            _input[_filled++] = stereo[i];
            if (_filled == Size) Transform();
            stereo[i] = stereo[i + 1] = _ready.TryDequeue(out float value) ? value : 0;
        }
    }

    private void Transform()
    {
        for (int i = 0; i < Size; i++)
        {
            _re[i] = _input[i] * _window[i];
            _im[i] = 0;
        }
        Fourier(_re, _im, inverse: false);
        Suppress();
        for (int k = 0; k < Bins; k++)
        {
            _re[k] *= _gains[k];
            _im[k] *= _gains[k];
            if (k is > 0 and < Size / 2)
            {
                _re[Size - k] = _re[k];
                _im[Size - k] = -_im[k];
            }
        }
        Fourier(_re, _im, inverse: true);
        for (int i = 0; i < Size; i++) _overlap[i] += _re[i] * _window[i];
        for (int i = 0; i < Hop; i++) _ready.Enqueue(_overlap[i]);
        Array.Copy(_overlap, Hop, _overlap, 0, Hop);
        Array.Clear(_overlap, Hop, Hop);
        Array.Copy(_input, Hop, _input, 0, Hop);
        _filled = Hop;
        _frame++;
    }

    private void Suppress()
    {
        bool renew = _frame % WindowFrames == WindowFrames - 1;
        for (int k = 0; k < Bins; k++)
        {
            float power = _re[k] * _re[k] + _im[k] * _im[k];
            _power[k] = _frame == 0 ? power : 0.85f * _power[k] + 0.15f * power;
            _candidate[k] = Math.Min(_candidate[k], _power[k]);
            _minimum[k] = Math.Min(_minimum[k], _power[k]);
            if (renew)
            {
                _minimum[k] = _candidate[k];
                _candidate[k] = _power[k];
            }

            float noise = Math.Max(_minimum[k] * NoiseBias, 1e-12f);
            float posterior = Math.Min(power / noise, 1000);
            float prior = 0.96f * _previousClean[k] / noise + 0.04f * Math.Max(posterior - 1, 0);
            float gain = Math.Max(prior / (1 + prior), Floor);
            _previousClean[k] = gain * gain * power;
            _gains[k] = gain;
        }
    }

    /// <summary>Transformée de Fourier rapide, sur place.</summary>
    internal static void Fourier(float[] re, float[] im, bool inverse)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i >= j) continue;
            (re[i], re[j]) = (re[j], re[i]);
            (im[i], im[j]) = (im[j], im[i]);
        }
        for (int length = 2; length <= n; length <<= 1)
        {
            float angle = (inverse ? 2 : -2) * MathF.PI / length;
            for (int k = 0; k < length / 2; k++)
            {
                var (sin, cos) = MathF.SinCos(angle * k);
                for (int i = k; i < n; i += length)
                {
                    int m = i + length / 2;
                    float r = re[m] * cos - im[m] * sin, t = re[m] * sin + im[m] * cos;
                    re[m] = re[i] - r;
                    im[m] = im[i] - t;
                    re[i] += r;
                    im[i] += t;
                }
            }
        }
        if (!inverse) return;
        for (int i = 0; i < n; i++)
        {
            re[i] /= n;
            im[i] /= n;
        }
    }
}
