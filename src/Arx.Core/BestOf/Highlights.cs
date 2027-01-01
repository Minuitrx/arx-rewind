using Arx.Core.Library;

namespace Arx.Core.BestOf;

/// <summary>Ce qu'on sait d'un clip avant de choisir ses moments.</summary>
public sealed record ClipStory
{
    public required string Path { get; init; }
    public required MediaInfo Media { get; init; }
    public required DateTime Date { get; init; }

    /// <summary>Niveau d'action tous les quarts de seconde, de 0 à 1.</summary>
    public required float[] Activity { get; init; }

    /// <summary>Volume de la voix à son plus fort. Sert à comparer les clips entre eux.</summary>
    public double Loudest { get; init; }
    public double[] Marks { get; init; } = [];
    public bool Favorite { get; init; }

    /// <summary>Un enregistrement peut contenir plusieurs bons moments. Un clip en a un, peu avant F8.</summary>
    public bool Recording { get; init; }
}

/// <param name="At">Instant le plus fort, en secondes dans le clip.</param>
public sealed record Moment(ClipStory Clip, double At, double Score);

/// <summary>Trouve les moments forts : repères posés en jeu, voix qui montent, jeu qui s'agite.</summary>
public static class Highlights
{
    public const double Step = Pov.PovDirector.Step;
    private const double Apart = 15;

    public static IReadOnlyList<Moment> Find(IReadOnlyList<ClipStory> clips)
    {
        double[] loud = [.. clips.Select(c => c.Loudest).Order()];
        var moments = new List<Moment>();
        foreach (var clip in clips)
        {
            if (clip.Media.Seconds < 2 || clip.Activity.Length < 4) continue;
            // Un cri vaut plus qu'une phrase calme. Comparé aux autres clips de la session, pas à une valeur fixe.
            double voice = loud.Length > 1 ? (double)loud.Count(l => l < clip.Loudest) / (loud.Length - 1) : 0.5;
            double bonus = (clip.Favorite ? 0.6 : 0) + 0.5 * voice;
            double[] level = Level(clip);
            var taken = new List<double>();
            foreach (double mark in clip.Marks)
            {
                // On marque après avoir vu : l'action est dans les secondes d'avant.
                double at = Peak(level, mark - 8, mark + 1);
                if (taken.Any(t => Math.Abs(t - at) < 4)) continue;
                taken.Add(at);
                moments.Add(new Moment(clip, at, 1 + bonus + level[Index(level, at)]));
            }
            int most = clip.Recording ? Math.Clamp((int)(clip.Media.Seconds / 60), 1, 12) : 1;
            while (taken.Count < most)
            {
                int best = -1;
                for (int i = 0; i < level.Length; i++)
                    if (taken.All(t => Math.Abs(t - i * Step) >= Apart) && (best < 0 || level[i] > level[best])) best = i;
                if (best < 0 || (taken.Count > 0 && level[best] < 0.35)) break;
                taken.Add(best * Step);
                moments.Add(new Moment(clip, best * Step, level[best] + bonus));
            }
        }
        return moments;
    }

    private static int Index(double[] level, double at) => Math.Clamp((int)(at / Step), 0, level.Length - 1);

    private static double Peak(double[] level, double from, double to)
    {
        int first = Index(level, from), last = Index(level, to);
        return Enumerable.Range(first, last - first + 1).MaxBy(i => level[i]) * Step;
    }

    /// <summary>Niveau lissé. Dans un clip, l'appui sur F8 suit l'action de peu : la fin compte davantage.</summary>
    private static double[] Level(ClipStory clip)
    {
        var level = new double[clip.Activity.Length];
        for (int i = 0; i < level.Length; i++)
        {
            double sum = 0, weights = 0;
            for (int k = Math.Max(0, i - 3); k <= Math.Min(level.Length - 1, i + 3); k++) { double w = 4 - Math.Abs(k - i); sum += w * Math.Max(0, clip.Activity[k]); weights += w; }
            double left = clip.Media.Seconds - i * Step;
            double place = clip.Recording ? 1 : left < 1 ? 0.6 : left <= 15 ? 1 : Math.Max(0.55, 1 - (left - 15) / 60);
            level[i] = sum / weights * place;
        }
        return level;
    }
}
