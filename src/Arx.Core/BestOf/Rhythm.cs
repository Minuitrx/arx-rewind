using Arx.Core.Pov;

namespace Arx.Core.BestOf;

/// <summary>Le rythme d'une musique : ses temps, et ceux qui commencent une mesure.</summary>
/// <param name="Beats">Instants des temps, en secondes.</param>
/// <param name="FirstBar">Rang du premier temps qui commence une mesure de quatre.</param>
/// <param name="Energy">Force de la musique à chaque temps, de 0 à 1.</param>
public sealed record Rhythm(double Tempo, double[] Beats, int FirstBar, float[] Energy)
{
    private const double Step = SoundPrint.StepSeconds;

    /// <summary>Nul si le fichier est trop court ou muet.</summary>
    public static Rhythm? Find(ReadOnlySpan<float> sound)
    {
        if (SoundPrint.Of(sound) is not { } print) return null;
        int frames = print.Frames;
        if (frames * Step < 8) return null;
        float[] attack = new float[frames], low = new float[frames];
        for (int f = 0; f < frames; f++)
        {
            var bands = print.From(f);
            for (int b = 0; b < SoundPrint.Bands; b++) attack[f] += Math.Max(0, bands[b]);
            low[f] = Math.Max(0, bands[0]) + Math.Max(0, bands[1]);
        }
        attack = Smooth(attack, 3);
        float mean = attack.Average(), spread = MathF.Sqrt(attack.Average(v => (v - mean) * (v - mean)));
        if (spread < 1e-6) return null;
        for (int f = 0; f < frames; f++) attack[f] = (attack[f] - mean) / spread;

        double period = Period(attack);
        int[] beats = Track(attack, period);
        if (beats.Length < 8) return null;
        int bar = 0;
        double best = double.NegativeInfinity;
        for (int phase = 0; phase < 4; phase++)
        {
            double sum = 0;
            int count = 0;
            for (int i = phase; i < beats.Length; i += 4, count++) sum += Near(low, beats[i]) + 0.3 * Near(attack, beats[i]);
            if (sum / count > best) (best, bar) = (sum / count, phase);
        }

        var times = beats.Select(b => b * Step + 0.016).ToList(); // milieu de la fenêtre d'analyse
        // Le silence du début et de la fin reçoit les temps qu'il aurait eus.
        double beat = (times[^1] - times[0]) / (times.Count - 1), total = (double)sound.Length / SoundPrint.Rate;
        while (times[0] - beat >= 0) { times.Insert(0, times[0] - beat); bar = (bar + 1) % 4; }
        while (times[^1] + beat < total) times.Add(times[^1] + beat);

        var energy = new float[times.Count];
        for (int i = 0; i < energy.Length; i++)
        {
            int from = Math.Clamp((int)(times[i] * SoundPrint.Rate), 0, sound.Length), to = Math.Clamp(from + (int)(beat * SoundPrint.Rate), from, sound.Length);
            double sum = 0;
            foreach (float v in sound[from..to]) sum += v * v;
            energy[i] = to > from ? (float)Math.Sqrt(sum / (to - from)) : 0;
        }
        float loudest = Math.Max(1e-6f, energy.Max());
        for (int i = 0; i < energy.Length; i++) energy[i] /= loudest;
        return new Rhythm(60 / beat, [.. times], bar, energy);
    }

    private static float Near(float[] values, int at) => values.AsSpan(Math.Max(0, at - 4), Math.Min(9, values.Length - Math.Max(0, at - 4))).ToArray().Max();

    private static float[] Smooth(float[] values, int half)
    {
        var result = new float[values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            float sum = 0, weights = 0;
            for (int k = -half; k <= half; k++)
                if (i + k >= 0 && i + k < values.Length) { float w = half + 1 - Math.Abs(k); sum += values[i + k] * w; weights += w; }
            result[i] = sum / weights;
        }
        return result;
    }

    /// <summary>Durée d'un temps, en pas : là où la musique se ressemble le plus, de préférence vers 120 par minute.</summary>
    private static double Period(float[] attack)
    {
        int shortest = (int)(60 / 200.0 / Step), longest = (int)(60 / 60.0 / Step);
        // Seules les 90 premières secondes comptent ici : le tempo d'un morceau change rarement.
        int length = Math.Min(attack.Length, (int)(90 / Step));
        var likeness = new double[4 * longest + 2];
        for (int lag = shortest; lag < likeness.Length && lag < length - 200; lag++)
        {
            double sum = 0;
            for (int i = lag; i < length; i++) sum += attack[i] * attack[i - lag];
            likeness[lag] = sum / (length - lag);
        }
        double best = double.NegativeInfinity, period = 0.5 / Step;
        for (int lag = shortest; lag <= longest; lag++)
        {
            double octave = Math.Log2(lag * Step / 0.5);
            double score = (likeness[lag] + 0.5 * likeness[2 * lag] + 0.5 * likeness[4 * lag]) * Math.Exp(-0.5 * octave * octave / 0.64);
            if (score <= best) continue;
            best = score;
            // Le même tempo, lu quatre temps plus loin, est quatre fois plus précis.
            int far = Enumerable.Range(4 * lag - 3, 7).MaxBy(k => k < likeness.Length ? likeness[k] : double.NegativeInfinity);
            double left = likeness[far - 1], middle = likeness[far], right = far + 1 < likeness.Length ? likeness[far + 1] : middle, bend = left - 2 * middle + right;
            period = (far + (bend < 0 ? Math.Clamp(0.5 * (left - right) / bend, -0.5, 0.5) : 0)) / 4;
        }
        return period;
    }

    /// <summary>Programmation dynamique : des temps réguliers, posés sur les attaques.</summary>
    private static int[] Track(float[] attack, double period)
    {
        const double tightness = 120;
        var score = new double[attack.Length];
        var from = new int[attack.Length];
        int near = (int)(period * 0.6), far = (int)(period * 1.6);
        var cost = new double[far + 1];
        for (int d = near; d <= far; d++) { double l = Math.Log(d / period); cost[d] = tightness * l * l; }
        for (int t = 0; t < attack.Length; t++)
        {
            double best = 0;
            from[t] = -1;
            for (int d = near; d <= far && t - d >= 0; d++)
                if (score[t - d] - cost[d] > best) (best, from[t]) = (score[t - d] - cost[d], t - d);
            score[t] = attack[t] + best;
        }
        int end = Enumerable.Range(Math.Max(0, attack.Length - far), Math.Min(far, attack.Length)).MaxBy(t => score[t]);
        var beats = new List<int>();
        for (int t = end; t >= 0; t = from[t]) beats.Add(t);
        beats.Reverse();
        return [.. beats];
    }
}
