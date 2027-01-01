using System.Numerics;
using System.Runtime.InteropServices;
using Arx.Core.Replay;

namespace Arx.Core.Pov;

/// <param name="Lag">Instant dans le second son moins instant dans le premier, en secondes.</param>
/// <param name="Strength">De combien le meilleur calage dépasse le meilleur des autres. Au-delà de 2, il est fiable.</param>
public readonly record struct SoundLag(double Lag, double Strength);

public enum SyncMethod { Voices, Game, Mix, OneVoice, Clock, None }

/// <param name="Offset">Instant dans le clip de l'ami moins instant dans le tien, pour la même action.</param>
/// <param name="Delay">Retard de Discord mesuré au passage, s'il a pu l'être.</param>
public sealed record SyncResult(double Offset, SyncMethod Method, double? Delay = null)
{
    public bool IsSure => Method is SyncMethod.Voices or SyncMethod.Game;
}

/// <summary>
/// Cale deux clips de la même action. L'horloge des PC donne une première idée, le son la corrige. Ta voix
/// est dans ton micro puis, en retard, dans le Discord de ton ami ; la sienne fait le trajet inverse. La
/// moyenne des deux écarts annule le retard de Discord.
/// </summary>
public static class SoundMatch
{
    /// <summary>Deux sons sans rapport atteignent 1,75 par hasard (docs/MULTI-POV.md).</summary>
    public const double Sure = 1.95;
    /// <summary>Assez pour confirmer un calage déjà sûr dans l'autre sens.</summary>
    private const double Likely = 1.3;

    /// <summary>Retard habituel de Discord, supposé quand une seule voix est entendue.</summary>
    private const double UsualDelay = 0.12;

    /// <param name="around">Écart attendu d'après les horloges.</param>
    /// <param name="reach">Recherche de part et d'autre, en secondes.</param>
    public static SoundLag? Find(SoundPrint? first, SoundPrint? second, double around, double reach)
    {
        if (first is null || second is null) return null;
        int center = (int)Math.Round(around / SoundPrint.StepSeconds), span = (int)Math.Ceiling(reach / SoundPrint.StepSeconds);
        var scores = new double[2 * span + 1];
        int least = (int)(3 / SoundPrint.StepSeconds);
        Parallel.For(0, scores.Length, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, i =>
        {
            int lag = center - span + i;
            int from = Math.Max(0, -lag), to = Math.Min(first.Frames, second.Frames - lag);
            // Trop peu de son commun : un hasard y passerait pour une certitude.
            if (to - from < least) { scores[i] = double.NegativeInfinity; return; }
            int length = Math.Min(to - from, 24000) * SoundPrint.Bands;
            scores[i] = Dot(first.From(from)[..length], second.From(from + lag)[..length]) / Math.Sqrt(length);
        });
        int best = 0;
        for (int i = 1; i < scores.Length; i++) if (scores[i] > scores[best]) best = i;
        if (double.IsInfinity(scores[best]) || scores[best] <= 0) return null;
        int near = (int)(0.06 / SoundPrint.StepSeconds);
        double other = 0;
        for (int i = 0; i < scores.Length; i++) if (Math.Abs(i - best) > near) other = Math.Max(other, scores[i]);
        double shift = 0;
        if (best > 0 && best < scores.Length - 1 && !double.IsInfinity(scores[best - 1]) && !double.IsInfinity(scores[best + 1]))
        {
            double left = scores[best - 1], right = scores[best + 1], bend = left - 2 * scores[best] + right;
            if (bend < 0) shift = Math.Clamp(0.5 * (left - right) / bend, -0.5, 0.5);
        }
        return new SoundLag((center - span + best + shift) * SoundPrint.StepSeconds, other > 0 ? scores[best] / other : 10);
    }

    private static float Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var left = MemoryMarshal.Cast<float, Vector<float>>(a);
        var right = MemoryMarshal.Cast<float, Vector<float>>(b);
        var sum = Vector<float>.Zero;
        for (int i = 0; i < left.Length; i++) sum += left[i] * right[i];
        float total = Vector.Sum(sum);
        for (int i = left.Length * Vector<float>.Count; i < a.Length; i++) total += a[i] * b[i];
        return total;
    }

    public static SyncResult Solve(IReadOnlyDictionary<AudioRole, SoundPrint?> mine, IReadOnlyDictionary<AudioRole, SoundPrint?> theirs, double? clock, double reach)
    {
        double around = clock ?? 0;
        SoundLag? Try(AudioRole a, AudioRole b) => Find(mine.GetValueOrDefault(a), theirs.GetValueOrDefault(b), around, reach) is { } lag && lag.Strength >= Likely ? lag : null;
        static SoundLag? Certain(SoundLag? lag) => lag is { } l && l.Strength >= Sure ? lag : null;

        var there = Try(AudioRole.Microphone, AudioRole.Chat);
        var back = Try(AudioRole.Chat, AudioRole.Microphone);
        // Un retard négatif ou d'une seconde n'existe pas : l'un des deux calages serait faux.
        if (there is { } out1 && back is { } in1 && Math.Max(out1.Strength, in1.Strength) >= Sure && (out1.Lag - in1.Lag) / 2 is > -0.02 and < 0.8)
            return new SyncResult((out1.Lag + in1.Lag) / 2, SyncMethod.Voices, Math.Max(0, (out1.Lag - in1.Lag) / 2));
        if (Certain(Try(AudioRole.Game, AudioRole.Game)) is { } game) return new SyncResult(game.Lag, SyncMethod.Game);
        if (Certain(there) is { } alone) return new SyncResult(alone.Lag - UsualDelay, SyncMethod.OneVoice);
        if (Certain(back) is { } single) return new SyncResult(single.Lag + UsualDelay, SyncMethod.OneVoice);
        // Le mélange contient Discord : le calage peut porter son retard.
        if (Certain(Try(AudioRole.Mix, AudioRole.Mix)) is { } mix) return new SyncResult(mix.Lag, SyncMethod.Mix);
        return clock is { } time ? new SyncResult(time, SyncMethod.Clock) : new SyncResult(0, SyncMethod.None);
    }
}
