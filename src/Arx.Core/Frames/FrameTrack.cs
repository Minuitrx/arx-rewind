namespace Arx.Core.Frames;

/// <summary>Un arrêt visible de l'image.</summary>
public readonly record struct Freeze(double Start, double Milliseconds);

/// <summary>Toutes les images d'un clip : leur instant dans le fichier, et le temps qu'elles ont mis.</summary>
public sealed class FrameTrack
{
    private const double Shortest = 50, Ratio = 3;

    public FrameTrack(float[] times, float[] milliseconds)
    {
        if (times.Length != milliseconds.Length) throw new ArgumentException("Un instant par image.");
        (Times, Milliseconds) = (times, milliseconds);
        if (times.Length == 0) return;
        float[] sorted = [.. milliseconds];
        Array.Sort(sorted);
        Median = sorted[sorted.Length / 2];
        Worst = sorted[^1];
        Average = 1000 / milliseconds.Average(m => (double)m);
        Low = 1000 / sorted[Math.Min(sorted.Length - 1, (int)Math.Ceiling(sorted.Length * 0.99) - 1)];
        Freezes = FindFreezes();
    }

    /// <summary>Instant d'arrivée de chaque image, en secondes dans le clip.</summary>
    public float[] Times { get; }
    public float[] Milliseconds { get; }

    /// <summary>Images par seconde, en moyenne.</summary>
    public double Average { get; }

    /// <summary>« 1 % bas » : 99 images sur 100 vont au moins à cette vitesse.</summary>
    public double Low { get; }
    public double Median { get; }
    public double Worst { get; }
    public IReadOnlyList<Freeze> Freezes { get; } = [];

    /// <summary>Un freeze dure au moins 50 ms, et trois fois le rythme habituel : un jeu bloqué à 20 images par seconde n'en a pas à chaque image.</summary>
    private List<Freeze> FindFreezes()
    {
        double limit = Math.Max(Shortest, Median * Ratio);
        var found = new List<Freeze>();
        for (int i = 0; i < Times.Length; i++)
        {
            if (Milliseconds[i] < limit) continue;
            double start = Math.Max(0, Times[i] - Milliseconds[i] / 1000.0);
            // Deux arrêts collés n'en font qu'un à l'œil.
            if (found.Count > 0 && start - (found[^1].Start + found[^1].Milliseconds / 1000) < 0.1)
                found[^1] = found[^1] with { Milliseconds = (Times[i] - found[^1].Start) * 1000 };
            else found.Add(new Freeze(start, Milliseconds[i]));
        }
        return found;
    }

    /// <summary>L'image affichée à un instant. Nul hors de la mesure.</summary>
    public double? At(double seconds)
    {
        int i = Array.BinarySearch(Times, (float)seconds);
        if (i < 0) i = ~i;
        return i < Times.Length && seconds >= Times[i] - Milliseconds[i] / 1000.0 - 0.001 ? Milliseconds[i] : null;
    }

    /// <summary>La pire image de chaque tranche. Zéro là où rien n'a été mesuré. Un freeze ne disparaît jamais dans une moyenne.</summary>
    public float[] Columns(int count, double seconds)
    {
        var columns = new float[count];
        for (int i = 0; i < Times.Length; i++)
        {
            int first = (int)Math.Max(0, (Times[i] - Milliseconds[i] / 1000.0) / seconds * count), last = Math.Min(count - 1, (int)(Times[i] / seconds * count));
            for (int c = first; c <= last; c++) columns[c] = Math.Max(columns[c], Milliseconds[i]);
        }
        return columns;
    }

    /// <summary>Garde les images d'un clip, sur sa surface la plus active : un autre logiciel peut dessiner par-dessus le jeu.</summary>
    public static FrameTrack From(IReadOnlyCollection<Frame> frames, long start, double seconds)
    {
        int main = frames.Count == 0 ? 0 : frames.CountBy(f => f.Chain).MaxBy(c => c.Value).Key;
        var kept = frames.Where(f => f.Chain == main).OrderBy(f => f.Ticks).Select(f => (Time: Util.Clock.ToSeconds(f.Ticks - start), f.Milliseconds))
            .Where(f => f.Time >= 0 && f.Time - f.Milliseconds / 1000 < seconds).ToList();
        return new FrameTrack([.. kept.Select(f => (float)f.Time)], [.. kept.Select(f => f.Milliseconds)]);
    }
}
