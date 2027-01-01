using System.Diagnostics;
using System.Text;
using Arx.Core.Frames;
using Arx.Core.Util;
using Xunit;

namespace Arx.Core.Tests;

public class FrameTests
{
    private const string Header = "Application,ProcessID,SwapChainAddress,Runtime,SyncInterval,PresentFlags,Dropped,TimeInSeconds,msInPresentAPI,msBetweenPresents,AllowsTearing,PresentMode,msUntilRenderComplete,msUntilDisplayed,msBetweenDisplayChange,QPCTime\r\n";
    private static string Row(string app, double ms, long qpc, string chain = "0x00000000AB12CD34") =>
        FormattableString.Invariant($"{app},4242,{chain},DXGI,0,512,0,12.50000000000000,0.05000000000000,{ms:0.00000000000000},1,Hardware: Independent Flip,1.2,3.4,{ms},{qpc}\r\n");

    private static List<Frame> Read(string text, int piece)
    {
        var reader = new FrameReader();
        var found = new List<Frame>();
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        for (int i = 0; i < bytes.Length; i += piece) reader.Read(bytes.AsSpan(i, Math.Min(piece, bytes.Length - i)), found.Add);
        return found;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(37)]
    [InlineData(100_000)]
    public void La_sortie_se_lit_quel_que_soit_son_decoupage(int piece)
    {
        long second = Stopwatch.Frequency;
        string text = "warning: une ligne avant les colonnes\r\n" + Header + Row("jeu.exe", 0, 0) + Row("jeu.exe", 6.94, second) + Row("Tom, Jerry & l'été.exe", 7.5, 2 * second)
            + "ligne abîmée\r\n" + new string('x', 9000) + "\r\n" + Row("jeu.exe", 250.25, 3 * second, "0x0000000000000001");
        var frames = Read(text, piece);
        Assert.Equal([6.94f, 7.5f, 250.25f], frames.Select(f => f.Milliseconds));
        Assert.Equal([Clock.Seconds(1), Clock.Seconds(2), Clock.Seconds(3)], frames.Select(f => f.Ticks));
        Assert.True(frames[0].Chain == frames[1].Chain && frames[1].Chain != frames[2].Chain);
    }

    private static List<Frame> Play(double seconds, double ms, params (double At, double Ms)[] stops)
    {
        var frames = new List<Frame>();
        for (double t = 0; t < seconds * 1000;)
        {
            double step = stops.FirstOrDefault(s => s.At * 1000 > t - ms && s.At * 1000 <= t) is { Ms: > 0 } stop ? stop.Ms : ms;
            t += step;
            frames.Add(new Frame(Clock.Seconds(t / 1000), (float)step, 1));
        }
        return frames;
    }

    [Fact]
    public void Les_freezes_sont_trouves_a_leur_place()
    {
        var track = FrameTrack.From(Play(60, 7, (20, 300), (40, 80)), Clock.Seconds(10), 40);
        Assert.Equal(2, track.Freezes.Count);
        Assert.Equal(10, track.Freezes[0].Start, 0.02);
        Assert.Equal(300, track.Freezes[0].Milliseconds, 1);
        Assert.Equal(30, track.Freezes[1].Start, 0.02);
        Assert.Equal(300, track.Worst, 1);
        Assert.InRange(track.Average, 139, 143);
        Assert.Equal(1000 / 7.0, track.Low, 0.1);
        Assert.Equal(300, track.At(10.2)!.Value, 1);
        Assert.Equal(7, track.At(5)!.Value, 0.01);
        Assert.Null(track.At(41));
        // Même réduit à cent colonnes, le freeze se voit.
        float[] columns = track.Columns(100, 40);
        Assert.Equal(300, columns[25], 1);
        Assert.All(columns, c => Assert.True(c >= 7 - 0.01));
    }

    [Fact]
    public void Un_jeu_lent_ou_bloque_a_30_n_est_pas_un_freeze_permanent()
    {
        Assert.Empty(FrameTrack.From(Play(20, 33.3), 0, 20).Freezes);
        Assert.Empty(FrameTrack.From(Play(20, 60), 0, 20).Freezes);
        Assert.Single(FrameTrack.From(Play(20, 33.3, (5, 400)), 0, 20).Freezes);
        Assert.Empty(FrameTrack.From([], 0, 20).Times);
    }

    [Fact]
    public void La_surface_principale_gagne_sur_un_affichage_ajoute()
    {
        var frames = Play(10, 10);
        frames.AddRange(Enumerable.Range(0, 20).Select(i => new Frame(Clock.Seconds(i * 0.5), 500, 2)));
        var track = FrameTrack.From(frames, 0, 10);
        Assert.Equal(100, track.Average, 0.5);
        Assert.Empty(track.Freezes);
    }

    [Fact]
    public void Le_journal_d_une_longue_partie_rend_le_bon_passage()
    {
        string folder = Directory.CreateTempSubdirectory("arx-fps-").FullName, path = Path.Combine(folder, "partie.bin");
        using (var log = new FrameLog(path))
        {
            var random = new Random(3);
            for (int i = 1; i <= 200_000; i++) log.Add(new Frame(Clock.Seconds(i * 0.005) + random.Next(-30_000, 30_000), 5, 1));
            var found = log.Between(Clock.Seconds(500), Clock.Seconds(530));
            Assert.InRange(found.Count, 5998, 6004);
            Assert.All(found, f => Assert.InRange(f.Ticks, Clock.Seconds(500), Clock.Seconds(530)));
            // La lecture ne gêne pas la suite de l'écriture.
            log.Add(new Frame(Clock.Seconds(2000), 7, 1));
            Assert.Equal(7, Assert.Single(log.Between(Clock.Seconds(1999), Clock.Seconds(2001))).Milliseconds);
            Assert.Equal(200_001, log.Count);
            Assert.Empty(log.Between(Clock.Seconds(3000), Clock.Seconds(3001)));
        }
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Une_mesure_se_garde_et_part_avec_son_clip()
    {
        var store = new FrameStore(Path.Combine(Directory.CreateTempSubdirectory("arx-fps-").FullName, "fluidite"));
        Assert.Null(store.Get("a"));
        store.Keep(["a"]);
        var track = FrameTrack.From(Play(30, 8, (12, 200)), 0, 30);
        store.Save("a", track);
        store.Save("b", track);
        var read = store.Get("a")!;
        Assert.Equal(track.Milliseconds, read.Milliseconds);
        Assert.Equal(track.Freezes, read.Freezes);
        store.Keep(["a"]);
        Assert.NotNull(store.Get("b")); // trop récent pour être jugé orphelin
        store.Forget("b");
        Assert.Null(store.Get("b"));
        Assert.NotNull(store.Get("a"));
    }
}
