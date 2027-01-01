using Arx.Core.BestOf;
using Arx.Core.Library;
using Arx.Core.Replay;

namespace Arx.Core.Tests;

public sealed class BestOfTests
{
    private const int Rate = 16000;

    /// <summary>Grosse caisse, caisse claire, charleston et basse : une musique simple au tempo connu.</summary>
    private static float[] Music(double tempo, double start, double seconds, int seed = 1, double quietUntil = 0)
    {
        var random = new Random(seed);
        var sound = new float[(int)(seconds * Rate)];
        double beat = 60 / tempo;
        void Hit(double at, double length, Func<double, double> wave)
        {
            int first = (int)(at * Rate);
            for (int i = 0; i < length * Rate && first + i < sound.Length; i++) sound[first + i] += (float)(wave((double)i / Rate) * (at < quietUntil ? 0.2 : 1));
        }
        for (int b = 0; start + b * beat < seconds; b++)
        {
            double at = start + b * beat;
            if (b % 4 is 0 or 2) Hit(at, 0.25, t => (b % 4 == 0 ? 0.8 : 0.55) * Math.Sin(2 * Math.PI * (55 * t + 6 * (1 - Math.Exp(-t * 30)))) * Math.Exp(-t * 14));
            else Hit(at, 0.18, t => 0.4 * (random.NextDouble() * 2 - 1) * Math.Exp(-t * 22));
            for (int h = 0; h < 2; h++) Hit(at + h * beat / 2, 0.05, t => 0.12 * (random.NextDouble() * 2 - 1) * Math.Exp(-t * 70));
            if (random.NextDouble() < 0.4) Hit(at + beat * 0.75, 0.2, t => 0.25 * Math.Sin(2 * Math.PI * 220 * t) * Math.Exp(-t * 9));
        }
        for (int i = 0; i < sound.Length; i++) sound[i] += (float)(0.06 * Math.Sin(2 * Math.PI * 330 * i / Rate) + 0.004 * (random.NextDouble() - 0.5));
        return sound;
    }

    [Theory]
    [InlineData(82, 0.3)]
    [InlineData(95, 1.1)]
    [InlineData(110.5, 0)]
    [InlineData(128, 0.47)]
    [InlineData(140, 2.2)]
    [InlineData(174, 0.2)]
    public void Les_temps_de_la_musique_sont_trouves(double tempo, double start)
    {
        var rhythm = Rhythm.Find(Music(tempo, start, 40))!;
        // Compter à moitié ou au double du tempo reste juste pour couper.
        double ratio = rhythm.Tempo / tempo;
        Assert.True(Math.Abs(ratio - 1) < 0.01 || Math.Abs(ratio - 0.5) < 0.005 || Math.Abs(ratio - 2) < 0.02, $"{rhythm.Tempo:0.0} pour {tempo}");
        double beat = 60 / tempo / (ratio > 1.5 ? 2 : 1);
        double[] errors = [.. rhythm.Beats.Where(b => b > start && b < 39).Select(b => Math.Abs((b - start) / beat - Math.Round((b - start) / beat)) * beat)];
        Assert.InRange(errors.Order().ElementAt(errors.Length * 9 / 10), 0, 0.025);
        if (Math.Abs(ratio - 1) < 0.01) Assert.InRange(((rhythm.Beats[rhythm.FirstBar] - start) / (4 * beat) + 100.1) % 1, 0, 0.2);
    }

    [Fact]
    public void Un_silence_n_a_pas_de_rythme()
    {
        Assert.Null(Rhythm.Find(new float[Rate * 20]));
        Assert.Null(Rhythm.Find(Music(120, 0, 5)));
    }

    private static MediaInfo Media(double seconds) => new() { Seconds = seconds, Width = 1920, Height = 1080, Fps = 60, VideoCodec = "h264", Audio = [new MediaTrack(0, AudioRole.Mix)] };

    private static ClipStory Clip(string name, double seconds, double peak, int minute = 0, double loud = 0.1)
    {
        var activity = new float[(int)(seconds * 4)];
        for (int i = 0; i < activity.Length; i++) activity[i] = (float)Math.Max(0.05, 1 - Math.Abs(i / 4.0 - peak) / 2);
        return new ClipStory { Path = name, Media = Media(seconds), Date = new DateTime(2027, 1, 1, 21, minute, 0), Activity = activity, Loudest = loud };
    }

    [Fact]
    public void Le_moment_fort_est_la_ou_ca_s_agite()
    {
        var moment = Assert.Single(Highlights.Find([Clip("a", 30, 22)]));
        Assert.InRange(moment.At, 21.5, 22.5);
        // Un repère l'emporte, et désigne l'action juste avant lui.
        var marked = Assert.Single(Highlights.Find([Clip("a", 60, 20) with { Marks = [24] }]));
        Assert.InRange(marked.At, 19, 21);
        Assert.True(marked.Score > moment.Score);
    }

    [Fact]
    public void Un_cri_et_un_favori_passent_devant()
    {
        var found = Highlights.Find([Clip("calme", 30, 20, 1, 0.05), Clip("cri", 30, 20, 2, 0.5), Clip("favori", 30, 20, 3, 0.1) with { Favorite = true }]);
        Assert.Equal(["favori", "cri", "calme"], found.OrderByDescending(m => m.Score).Select(m => m.Clip.Path));
    }

    [Fact]
    public void Un_long_enregistrement_donne_plusieurs_moments_espaces()
    {
        var activity = new float[4 * 600];
        foreach (int at in new[] { 60, 64, 200, 480 }) for (int i = at * 4 - 4; i < at * 4 + 4; i++) activity[i] = 1;
        var clip = Clip("long", 600, 0) with { Activity = activity, Recording = true };
        double[] found = [.. Highlights.Find([clip]).Select(m => m.At).Order()];
        Assert.Equal(3, found.Length);
        Assert.InRange(found[1], 198, 202);
    }

    [Fact]
    public void Coupes_et_actions_tombent_sur_les_temps()
    {
        var rhythm = Rhythm.Find(Music(128, 0.4, 90, quietUntil: 20))!;
        var clips = Enumerable.Range(0, 9).Select(i => Clip($"c{i}", 30, 12 + i * 1.7, i, 0.1 + 0.05 * (i * 5 % 9))).ToList();
        var plan = BestOfPlanner.Build(Highlights.Find(clips), rhythm, 30);
        Assert.InRange(plan.Seconds, 26, 34);
        // L'introduction calme est sautée.
        Assert.True(plan.MusicStart > 18);
        double at = plan.MusicStart;
        double Off(double time) => rhythm.Beats.Min(b => Math.Abs(b - time));
        foreach (var shot in plan.Shots)
        {
            Assert.InRange(Off(at), 0, 0.02);
            Assert.InRange(Off(at + shot.Moment.At - shot.In), 0, 0.02);
            Assert.True(shot.In >= 0 && shot.Out <= 30 && shot.In < shot.Moment.At && shot.Out > shot.Moment.At);
            at += shot.Out - shot.In;
        }
        // L'ordre de la soirée, et le plus fort à la fin.
        Assert.Equal(plan.Shots.SkipLast(1).Select(s => s.Moment.Clip.Date).Order(), plan.Shots.SkipLast(1).Select(s => s.Moment.Clip.Date));
        Assert.Equal(plan.Shots.Max(s => s.Moment.Score), plan.Shots[^1].Moment.Score);
    }

    [Fact]
    public void Peu_de_clips_ou_des_clips_courts_donnent_un_montage_valable()
    {
        var plan = BestOfPlanner.Build(Highlights.Find([Clip("court", 3, 1), Clip("bord", 20, 19.8, 1)]), null, 60);
        Assert.Equal(2, plan.Shots.Count);
        Assert.All(plan.Shots, s => Assert.True(s.In >= 0 && s.Out <= s.Moment.Clip.Media.Seconds && s.Out - s.In > 1.5));
        Assert.Empty(BestOfPlanner.Build([], null, 30).Shots);
    }
}
