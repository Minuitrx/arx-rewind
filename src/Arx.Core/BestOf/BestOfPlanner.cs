namespace Arx.Core.BestOf;

/// <param name="In">Début du plan dans le clip.</param>
public sealed record BestShot(Moment Moment, double In, double Out);

/// <param name="MusicStart">Instant de la musique où commence le montage.</param>
public sealed record BestOfPlan(IReadOnlyList<BestShot> Shots, double MusicStart)
{
    public double Seconds => Shots.Sum(s => s.Out - s.In);
}

/// <summary>Assemble les moments forts : chaque coupe et chaque action tombent sur un temps de la musique.</summary>
public static class BestOfPlanner
{
    /// <param name="rhythm">Nul : montage sans musique, avec des plans de durée fixe.</param>
    public static BestOfPlan Build(IReadOnlyList<Moment> moments, Rhythm? rhythm, double target)
    {
        if (moments.Count == 0) return new BestOfPlan([], 0);
        double beat = rhythm is null ? 0.5 : 60 / rhythm.Tempo;
        // Un plan dure une ou deux mesures, entre 2 et 7 secondes environ.
        int bar = 4;
        while (bar * beat < 1.9) bar *= 2;
        while (bar * beat > 4) bar /= 2;
        double one = bar * beat;
        if (rhythm is not null) target = Math.Min(target, rhythm.Beats[^1] - rhythm.Beats[0]);
        int bars = Math.Max(1, (int)Math.Round(target / one));

        // Les meilleurs d'abord. Le premier quart a droit à deux mesures.
        var ranked = moments.OrderByDescending(m => m.Score).ToList();
        var chosen = new List<(Moment Moment, int Bars)>();
        foreach (var moment in ranked)
        {
            int left = bars - chosen.Sum(c => c.Bars);
            if (left <= 0) break;
            chosen.Add((moment, 1));
        }
        for (int i = 0; i < chosen.Count && chosen.Sum(c => c.Bars) < bars; i++) chosen[i] = (chosen[i].Moment, 2);
        // Plus de place que de moments : les meilleurs durent encore un peu, sans s'étirer.
        for (int i = 0; i < chosen.Count && chosen.Sum(c => c.Bars) < bars; i++) chosen[i] = (chosen[i].Moment, 3);

        // Dans l'ordre de la soirée, mais le meilleur moment ferme le montage.
        var finale = chosen[0];
        var order = chosen.Skip(1).OrderBy(c => c.Moment.Clip.Date).ThenBy(c => c.Moment.At).Append(finale).ToList();

        int at = rhythm is null ? 0 : Start(rhythm, order.Sum(c => c.Bars) * bar);
        double TimeOf(int index) => rhythm is null ? index * beat : index < rhythm.Beats.Length ? rhythm.Beats[index] : rhythm.Beats[^1] + (index - rhythm.Beats.Length + 1) * beat;
        double start = TimeOf(at);
        var shots = new List<BestShot>();
        foreach (var (moment, count) in order)
        {
            int beats = count * bar, lead = beats * 5 / 8;
            double length = TimeOf(at + beats) - TimeOf(at), limit = moment.Clip.Media.Seconds;
            double first = moment.At - (TimeOf(at + lead) - TimeOf(at));
            // Trop près d'un bord du clip : glisser d'un temps entier garde l'action sur un temps.
            while (first < 0 && first + beat + length <= limit) first += beat;
            while (first + length > limit && first - beat >= 0) first -= beat;
            first = Math.Clamp(first, 0, Math.Max(0, limit - length));
            double last = Math.Min(limit, first + length);
            if (last - first < 0.5) continue;
            shots.Add(new BestShot(moment, first, last));
            at += beats;
        }
        return new BestOfPlan(shots, start);
    }

    /// <summary>Recale chaque coupe d'un montage modifié sur le temps de musique le plus proche, en bougeant la fin des morceaux.</summary>
    public static IReadOnlyList<Editing.EditPart> Snap(IReadOnlyList<Editing.EditPart> parts, Rhythm rhythm, double musicStart)
    {
        var result = new List<Editing.EditPart>();
        double at = musicStart;
        foreach (var part in parts)
        {
            double end = at + part.Seconds, most = at + (part.Media.Seconds - part.In) / part.Speed;
            var near = rhythm.Beats.Where(b => b > at + 0.25 && b <= most + 0.001).ToList();
            if (near.Count > 0) end = near.MinBy(b => Math.Abs(b - end));
            result.Add(part with { Out = Math.Min(part.Media.Seconds, part.In + (end - at) * part.Speed) });
            at = end;
        }
        return result;
    }

    /// <summary>La partie la plus intense de la musique, à partir d'un début de mesure.</summary>
    private static int Start(Rhythm rhythm, int beats)
    {
        int best = rhythm.FirstBar;
        double most = -1;
        for (int i = rhythm.FirstBar; i + beats <= rhythm.Beats.Length; i += 4)
        {
            double sum = 0;
            for (int k = i; k < i + beats; k++) sum += rhythm.Energy[k];
            // À force égale, le début du morceau : on le reconnaît mieux.
            if (sum > most * 1.02) (most, best) = (sum, i);
        }
        return best;
    }
}
