using Arx.Core.Editing;
using Arx.Core.Library;
using Arx.Core.Pov;
using Arx.Core.Replay;

namespace Arx.Core.Tests;

public sealed class PovTests
{
    private static MediaInfo Media(double seconds = 30) => new() { Seconds = seconds, Width = 1920, Height = 1080, Fps = 60, VideoCodec = "h264", Audio = [new MediaTrack(0, AudioRole.Mix)] };
    private static EditAngle Angle(double offset, double seconds = 30) => new() { Path = "ami", Media = Media(seconds), Offset = offset };
    private static EditPart Part(double from, double to, EditView view, params EditAngle[] angles) => new() { Path = "moi", Media = Media(), In = from, Out = to, View = view, Angles = angles };

    [Theory]
    [InlineData(1920, 1080, 2)]
    [InlineData(1920, 1080, 3)]
    [InlineData(1920, 1080, 4)]
    [InlineData(1080, 1920, 2)]
    [InlineData(1080, 1920, 3)]
    [InlineData(854, 480, 4)]
    [InlineData(1280, 720, 3)]
    public void Les_cases_remplissent_l_image_sans_se_chevaucher(int width, int height, int cameras)
    {
        foreach (var layout in new[] { ViewLayout.Split, ViewLayout.Inset })
        {
            var cells = ViewCells.Of(new EditView(layout), [.. Enumerable.Range(0, cameras)], width, height);
            Assert.Equal(cameras, cells.Select(c => c.Camera).Distinct().Count());
            Assert.All(cells, c => Assert.True(c.X >= 0 && c.Y >= 0 && c.X + c.Width <= width && c.Y + c.Height <= height && (c.X | c.Y | c.Width | c.Height) % 2 == 0));
            var apart = layout == ViewLayout.Split ? cells : [.. cells.Skip(1)];
            for (int i = 0; i < apart.Count; i++)
                for (int j = i + 1; j < apart.Count; j++)
                    Assert.True(apart[i].X + apart[i].Width <= apart[j].X || apart[j].X + apart[j].Width <= apart[i].X || apart[i].Y + apart[i].Height <= apart[j].Y || apart[j].Y + apart[j].Height <= apart[i].Y);
            if (layout == ViewLayout.Split) Assert.True(cells.Sum(c => (double)c.Width * c.Height) > 0.97 * width * height);
        }
    }

    [Theory]
    [InlineData(1920, 1080, 0)]
    [InlineData(2560, 1080, 0)]
    [InlineData(1280, 1024, 0)]
    [InlineData(1920, 1080, 1)]
    [InlineData(2560, 1080, 1)]
    public void Une_zone_tracee_revient_a_sa_place(int width, int height, int cell)
    {
        var media = Media() with { Width = width, Height = height };
        var place = new ViewCell[] { new(0, 0, 0, 1920, 1080), new(0, 962, 0, 958, 1080) }[cell];
        var box = new Arx.Core.Shield.Box(0.45, 0.4, 0.1, 0.2);
        var back = ViewCells.Unplace(ViewCells.Place(box, media, place, 1920, 1080), media, place, 1920, 1080);
        Assert.Equal(box.X, back.X, 6);
        Assert.Equal(box.Y, back.Y, 6);
        Assert.Equal(box.Width, back.Width, 6);
        Assert.Equal(box.Height, back.Height, 6);
        // Rognée par la case : plus rien à montrer.
        if (cell == 1) Assert.Equal(0, ViewCells.Place(new Arx.Core.Shield.Box(0, 0, 0.1, 0.1), media, place, 1920, 1080).Area);
    }

    [Fact]
    public void Une_camera_qui_ne_filmait_pas_n_est_jamais_montree()
    {
        // L'ami a commencé 10 s plus tard.
        Assert.Equal([0], Part(0, 8, new EditView(ViewLayout.Single, 1), Angle(-10)).Visible);
        Assert.Equal([1], Part(0, 12, new EditView(ViewLayout.Single, 1), Angle(-10)).Visible);
        Assert.Equal([0, 2], Part(0, 8, new EditView(ViewLayout.Split), Angle(-10), Angle(3)).Visible);
        Assert.Equal([0], Part(0, 8, new EditView(ViewLayout.Split), Angle(40)).Visible);
    }

    [Fact]
    public void Un_clip_sans_autre_vue_se_recopie_toujours()
    {
        Assert.True(new EditProject { Parts = [Part(0, 8, new EditView(), Angle(0))] }.CanCopy);
        Assert.False(new EditProject { Parts = [Part(0, 8, new EditView(ViewLayout.Single, 1), Angle(0))] }.CanCopy);
    }

    [Fact]
    public void Seuls_les_fichiers_visibles_sont_lus()
    {
        var project = new EditProject { Parts = [Part(2, 8, new EditView(ViewLayout.Single, 1), Angle(1.5))] };
        var still = FilterGraph.Build(project, 640, 360, 30, video: true, audio: false);
        Assert.DoesNotContain("moi", still.Inputs);
        Assert.Equal(["-ss", "3.5", "-t", "6", "-i", "ami"], still.Inputs);
        Assert.Contains("moi", FilterGraph.Build(project, 640, 360, 30, video: true, audio: true).Inputs);
    }

    private static float[] Busy(int steps, params (int From, int To)[] when) => [.. Enumerable.Range(0, steps).Select(i => when.Any(w => i >= w.From && i < w.To) ? 1f : 0)];

    [Fact]
    public void La_camera_va_vers_l_action_sans_papillonner()
    {
        // 30 s. L'ami s'agite de 10 à 16 s, puis un quart de seconde à 22 s.
        var shots = PovDirector.Cut([Busy(120, (0, 30), (70, 110)), Busy(120, (40, 64), (88, 89))], 100, 130);
        Assert.Equal([0, 1, 0], shots.Select(s => s.Camera));
        Assert.InRange(shots[1].Start, 107.5, 110);
        Assert.InRange(shots[1].End, 115.5, 117.5);
        Assert.Equal((100, 130), (shots[0].Start, shots[^1].End));
    }

    [Fact]
    public void Une_camera_absente_n_est_jamais_choisie()
    {
        float[] friend = Busy(120, (0, 120));
        Array.Fill(friend, -1, 0, 60);
        var shots = PovDirector.Cut([new float[120], friend], 0, 30);
        Assert.Equal([0, 1], shots.Select(s => s.Camera));
        Assert.InRange(shots[1].Start, 15, 15.5);
        Assert.Equal([new PovShot(0, 3, 0)], PovDirector.Cut([Busy(12), Busy(12, (0, 12))], 0, 3));
    }

    [Fact]
    public void Deux_sons_sans_rapport_ne_se_calent_pas()
    {
        var random = new Random(4);
        float[] Noise() => [.. Enumerable.Range(0, 16000 * 12).Select(i => (float)((random.NextDouble() - 0.5) * (random.NextDouble() < 0.5 ? 0.2 : 0.02)))];
        float[] shared = Noise();
        Dictionary<AudioRole, SoundPrint?> Of(float[] game) => new() { [AudioRole.Game] = SoundPrint.Of(game) };
        Assert.Equal(new SyncResult(0.5, SyncMethod.Clock), SoundMatch.Solve(Of(shared), Of(Noise()), 0.5, 5));
        Assert.Equal(SyncMethod.None, SoundMatch.Solve(Of(shared), Of(Noise()), null, 10).Method);
        var found = SoundMatch.Solve(Of(shared[16000..]), Of(shared), null, 10);
        Assert.Equal(SyncMethod.Game, found.Method);
        Assert.Equal(1, found.Offset, 2);
        Assert.Null(SoundPrint.Of(new float[16000 * 5]));
    }
}
