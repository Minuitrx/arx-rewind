namespace Arx.Core.Pov;

/// <summary>
/// Empreinte d'un son : ce qui apparaît, bande de fréquences par bande, toutes les 5 ms. Deux enregistrements
/// du même événement se ressemblent ainsi même si l'un est passé par Discord ou sous du bruit de jeu.
/// </summary>
public sealed class SoundPrint
{
    public const int Rate = 16000, Hop = 80, Bands = 14;
    private const int Window = 512;
    public const double StepSeconds = (double)Hop / Rate;

    private readonly float[] _values;
    public int Frames { get; }

    private SoundPrint(float[] values, int frames) => (_values, Frames) = (values, frames);

    internal ReadOnlySpan<float> From(int frame) => _values.AsSpan(frame * Bands);

    /// <summary>Nul si la piste est muette : il n'y a alors rien à comparer.</summary>
    public static SoundPrint? Of(ReadOnlySpan<float> sound)
    {
        int frames = (sound.Length - Window) / Hop + 1;
        if (frames < 200) return null;
        // Bandes régulières à l'oreille, de 150 Hz à 7 kHz.
        Span<int> edges = stackalloc int[Bands + 1];
        static double Mel(double hertz) => 2595 * Math.Log10(1 + hertz / 700);
        static double Hertz(double mel) => 700 * (Math.Pow(10, mel / 2595) - 1);
        for (int b = 0; b <= Bands; b++)
        {
            edges[b] = (int)Math.Round(Hertz(Mel(150) + (Mel(7000) - Mel(150)) * b / Bands) * Window / Rate);
            if (b > 0) edges[b] = Math.Max(edges[b], edges[b - 1] + 1);
        }
        var shape = new float[Window];
        for (int i = 0; i < Window; i++) shape[i] = 0.5f - 0.5f * MathF.Cos(2 * MathF.PI * i / Window);

        var levels = new float[frames * Bands];
        var re = new float[Window];
        var im = new float[Window];
        double loudest = 0;
        for (int f = 0; f < frames; f++)
        {
            var part = sound.Slice(f * Hop, Window);
            for (int i = 0; i < Window; i++) re[i] = part[i] * shape[i];
            Array.Clear(im);
            Transform(re, im);
            for (int b = 0; b < Bands; b++)
            {
                float energy = 0;
                for (int k = edges[b]; k < edges[b + 1]; k++) energy += re[k] * re[k] + im[k] * im[k];
                levels[f * Bands + b] = energy / (edges[b + 1] - edges[b]);
                loudest = Math.Max(loudest, energy);
            }
        }
        if (loudest < 1e-3) return null;

        var rises = new float[frames * Bands];
        const int back = 4; // comparé à 20 ms plus tôt
        for (int b = 0; b < Bands; b++)
        {
            // Le plancher suit le niveau de la bande : le souffle entre deux mots ne compte pas.
            double average = 0;
            for (int f = 0; f < frames; f++) average += levels[f * Bands + b];
            float floor = (float)(average / frames * 0.02 + 1e-7);
            double sum = 0, squares = 0;
            for (int f = back; f < frames; f++)
            {
                float rise = Math.Max(0, MathF.Log(levels[f * Bands + b] + floor) - MathF.Log(levels[(f - back) * Bands + b] + floor));
                rises[f * Bands + b] = rise;
                sum += rise;
                squares += rise * rise;
            }
            double mean = sum / frames, spread = Math.Sqrt(Math.Max(1e-12, squares / frames - mean * mean));
            for (int f = 0; f < frames; f++) rises[f * Bands + b] = (float)((rises[f * Bands + b] - mean) / spread);
        }
        return new SoundPrint(rises, frames);
    }

    /// <summary>Transformée de Fourier rapide, sur place. La taille est une puissance de deux.</summary>
    internal static void Transform(Span<float> re, Span<float> im)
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
        for (int size = 2; size <= n; size <<= 1)
        {
            float angle = -2 * MathF.PI / size;
            int half = size / 2;
            for (int k = 0; k < half; k++)
            {
                float c = MathF.Cos(angle * k), s = MathF.Sin(angle * k);
                for (int i = k; i < n; i += size)
                {
                    int j = i + half;
                    float x = re[j] * c - im[j] * s, y = re[j] * s + im[j] * c;
                    (re[j], im[j]) = (re[i] - x, im[i] - y);
                    re[i] += x;
                    im[i] += y;
                }
            }
        }
    }
}
