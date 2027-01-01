namespace Arx.Core.Pov;

/// <param name="Camera">Caméra montrée à partir de cet instant.</param>
public readonly record struct PovShot(double Start, double End, int Camera);

/// <summary>Choisit la caméra à montrer : celle de la personne à qui il arrive quelque chose, sans papillonner.</summary>
public static class PovDirector
{
    public const double Step = 0.25;

    /// <param name="activity">Pour chaque caméra, un niveau de 0 à 1 tous les quarts de seconde. Négatif : cette caméra ne filmait pas.</param>
    /// <param name="shortest">Durée minimale d'un plan, en secondes.</param>
    public static IReadOnlyList<PovShot> Cut(IReadOnlyList<float[]> activity, double start, double end, double shortest = 2.5)
    {
        int steps = activity.Count == 0 ? 0 : activity.Min(a => a.Length), least = Math.Max(1, (int)Math.Round(shortest / Step));
        if (activity.Count < 2 || steps < 2 * least) return [new PovShot(start, end, 0)];
        // Une seconde d'avance : on voit l'action commencer, pas seulement sa fin.
        var score = activity.Select(a => Enumerable.Range(0, steps).Select(i =>
            a[i] < 0 ? -10 : Enumerable.Range(Math.Max(0, i - 2), 7).Where(k => k < steps).Average(k => (double)Math.Max(0, a[k]))).ToArray()).ToArray();
        // Programmation dynamique : le meilleur montage dont chaque plan dure au moins `least` pas.
        int cameras = score.Length;
        var sums = score.Select(s => { var c = new double[steps + 1]; for (int i = 0; i < steps; i++) c[i + 1] = c[i] + s[i]; return c; }).ToArray();
        const double change = 0.9;
        var best = new double[steps + 1, cameras];
        var from = new (int Step, int Camera)[steps + 1, cameras];
        for (int i = 0; i <= steps; i++)
            for (int c = 0; c < cameras; c++)
            {
                best[i, c] = double.NegativeInfinity;
                if (i < least) continue;
                best[i, c] = sums[c][i];
                from[i, c] = (0, -1);
                if (best[i - 1, c] + score[c][i - 1] is var longer && i - 1 >= least && longer > best[i, c])
                {
                    best[i, c] = longer;
                    from[i, c] = (i - 1, c);
                }
                int cut = i - least;
                if (cut < least) continue;
                for (int o = 0; o < cameras; o++)
                    if (o != c && best[cut, o] + sums[c][i] - sums[c][cut] - change is var other && other > best[i, c])
                    {
                        best[i, c] = other;
                        from[i, c] = (cut, o);
                    }
            }
        int at = steps, camera = Enumerable.Range(0, cameras).MaxBy(c => best[steps, c]);
        var shots = new List<PovShot>();
        double until = end;
        while (true)
        {
            var (step, previous) = from[at, camera];
            if (previous == camera) { at = step; continue; }
            double begin = previous < 0 ? start : start + step * Step;
            shots.Insert(0, new PovShot(begin, until, camera));
            if (previous < 0) return shots;
            (until, at, camera) = (begin, step, previous);
        }
    }

    /// <summary>Niveau d'une piste par quart de seconde, ramené entre 0 et 1 par rapport à ses propres moments forts.</summary>
    public static float[] Levels(ReadOnlySpan<float> sound, int rate)
    {
        int size = (int)(rate * Step), steps = sound.Length / size;
        var levels = new float[steps];
        for (int i = 0; i < steps; i++)
        {
            double sum = 0;
            foreach (float v in sound.Slice(i * size, size)) sum += v * v;
            levels[i] = (float)Math.Sqrt(sum / size);
        }
        return Spread(levels);
    }

    /// <summary>Ramène des volumes entre 0 (calme habituel) et 1 (moments les plus forts).</summary>
    public static float[] Spread(float[] levels)
    {
        int steps = levels.Length;
        if (steps == 0) return levels;
        float[] sorted = [.. levels.Order()];
        float quiet = sorted[steps / 5], loud = Math.Max(sorted[(int)(steps * 0.97)], 0.004f);
        // Un souffle ou une pluie continue varie peu : ce n'est pas de l'action.
        float relief = Math.Clamp((loud / Math.Max(quiet, 1e-5f) - 1.3f) / 2, 0, 1);
        for (int i = 0; i < steps; i++) levels[i] = Math.Clamp((levels[i] - quiet) / Math.Max(0.002f, loud - quiet), 0, 1) * relief;
        return levels;
    }
}
