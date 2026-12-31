using System.Collections.Concurrent;
using Arx.Core.Clips;
using Arx.Core.Replay;
using Arx.Core.Util;

namespace Arx.Core.Tests;

public class ClipServiceTests
{
    /// <summary>Capture simulée en temps réel, avec le retard d'un encodeur.</summary>
    private sealed class LiveFeed : IDisposable
    {
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _task;
        public long Origin { get; }

        public LiveFeed(ReplayBuffer buffer, string game = "Jeu", double secondsAlreadyStored = 40, int delayFrames = 4)
        {
            Origin = Clock.Now - Clock.Seconds(secondsAlreadyStored);
            buffer.BeginEpoch(Fake.Epoch(game, Origin));
            int stored = (int)(secondsAlreadyStored * Fake.Fps) - delayFrames;
            Fake.Feed(buffer, 0, stored);
            _task = Task.Run(() =>
            {
                int next = stored;
                while (!_stop.IsCancellationRequested)
                {
                    int due = (int)((Clock.Now - Origin) * Fake.Fps / Clock.TicksPerSecond) - delayFrames;
                    if (due > next) { Fake.Feed(buffer, next, due - next); next = due; }
                    Thread.Sleep(3);
                }
            });
        }

        public int FrameAt(long ticks) => (int)((ticks - Origin) * Fake.Fps / Clock.TicksPerSecond);
        public void Dispose() { _stop.Cancel(); _task.Wait(); }
    }

    private sealed class Bench : IDisposable
    {
        public readonly TempFolder Folder = new();
        public readonly FakeSource Source = new();
        public readonly FakeWriter Writer = new();
        public readonly ClipJournal Journal;
        public readonly ClipService Service;
        public readonly ConcurrentQueue<ClipSaved> Saved = new();
        public readonly ConcurrentQueue<(string Message, bool WillRetry)> Failed = new();
        public string Clips => Folder.Sub("clips");
        public string Rescue => Folder.Sub("secours");

        public Bench(TimeSpan? merge = null)
        {
            Source.Buffer = new ReplayBuffer(new DiskSegmentStorage(Folder.Sub("tampon")), TimeSpan.FromSeconds(30));
            Journal = new ClipJournal(Folder.Sub("attente"));
            Service = new ClipService(Source, Writer, Journal, () => Clips, Rescue, new ClipOptions
            {
                MergeWindow = merge ?? TimeSpan.FromMilliseconds(200),
                RetryDelay = TimeSpan.FromMilliseconds(5),
            });
            Service.Saved += Saved.Enqueue;
            Service.Failed += (m, r) => Failed.Enqueue((m, r));
        }

        public void Finish() => Assert.True(Service.WaitIdle(TimeSpan.FromSeconds(20)));
        public void Dispose() { Service.Dispose(); Source.Buffer?.Dispose(); Folder.Dispose(); }
    }

    [Fact]
    public void Changer_de_tampon_juste_apres_l_appui_ne_perd_pas_le_clip()
    {
        using var bench = new Bench();
        var old = bench.Source.Buffer!;
        long press;
        using (new LiveFeed(old))
        {
            press = Clock.Now;
            Assert.Equal(ClipRequestResult.Accepted, bench.Service.RequestClip(press, TimeSpan.FromSeconds(10)));
        }
        old.Dispose();
        bench.Source.Buffer = new ReplayBuffer(new MemorySegmentStorage(), TimeSpan.FromSeconds(30));
        bench.Finish();
        Assert.InRange(Assert.Single(bench.Saved).Seconds, 9, 13);
        Assert.Empty(bench.Failed);
    }

    [Fact]
    public void Le_clip_contient_l_instant_exact_de_l_appui()
    {
        using var bench = new Bench();
        using var feed = new LiveFeed(bench.Source.Buffer!);
        long press = Clock.Now;
        Assert.Equal(ClipRequestResult.Accepted, bench.Service.RequestClip(press, TimeSpan.FromSeconds(30)));
        bench.Finish();

        var saved = Assert.Single(bench.Saved);
        var frames = FakeWriter.Frames(saved.Path);
        Assert.InRange(frames[^1], feed.FrameAt(press) - 1, feed.FrameAt(press) + 1);
        Assert.InRange(saved.Seconds, 30, 32.1);
        Assert.Equal(Enumerable.Range(frames[0], frames.Count), frames);
    }

    [Fact]
    public void Cinquante_appuis_pendant_des_sauvegardes_lentes_donnent_cinquante_clips()
    {
        using var bench = new Bench(merge: TimeSpan.Zero);
        bench.Writer.Delay = TimeSpan.FromMilliseconds(20);
        using var feed = new LiveFeed(bench.Source.Buffer!);
        var presses = new List<long>();
        for (int i = 0; i < 50; i++)
        {
            presses.Add(Clock.Now);
            Assert.Equal(ClipRequestResult.Accepted, bench.Service.RequestClip(presses[^1], TimeSpan.FromSeconds(15)));
            Thread.Sleep(5);
        }
        bench.Finish();

        Assert.Equal(50, bench.Saved.Count);
        Assert.Empty(bench.Failed);
        foreach (var (press, saved) in presses.Zip(bench.Saved))
        {
            var frames = FakeWriter.Frames(saved.Path);
            Assert.InRange(frames[^1], feed.FrameAt(press) - 1, feed.FrameAt(press) + 1);
            Assert.True(frames[0] <= feed.FrameAt(press - Clock.Seconds(15)));
        }
    }

    [Fact]
    public void Deux_appuis_rapproches_donnent_un_clip_prolonge()
    {
        using var bench = new Bench(merge: TimeSpan.FromMilliseconds(500));
        using var feed = new LiveFeed(bench.Source.Buffer!);
        bench.Service.RequestClip(Clock.Now, TimeSpan.FromSeconds(15));
        Thread.Sleep(150);
        long second = Clock.Now;
        Assert.Equal(ClipRequestResult.Extended, bench.Service.RequestClip(second, TimeSpan.FromSeconds(15)));
        bench.Finish();
        var frames = FakeWriter.Frames(Assert.Single(bench.Saved).Path);
        Assert.InRange(frames[^1], feed.FrameAt(second) - 1, feed.FrameAt(second) + 1);
    }

    [Fact]
    public void Un_appui_apres_la_fin_du_jeu_garde_les_dernieres_images()
    {
        using var bench = new Bench();
        var buffer = bench.Source.Buffer!;
        buffer.BeginEpoch(Fake.Epoch(origin: Clock.Now - Clock.Seconds(100)));
        Fake.Feed(buffer, 0, 60 * 60);
        buffer.EndEpoch();
        bench.Source.IsLive = false;
        Assert.Equal(ClipRequestResult.Accepted, bench.Service.RequestClip(Clock.Now, TimeSpan.FromSeconds(20)));
        bench.Finish();
        var saved = Assert.Single(bench.Saved);
        Assert.Equal(60 * 60 - 1, FakeWriter.Frames(saved.Path)[^1]);
        Assert.InRange(saved.Seconds, 20, 22.1);
    }

    [Fact]
    public void Sans_capture_la_demande_est_refusee_explicitement()
    {
        using var bench = new Bench();
        Assert.Equal(ClipRequestResult.NothingToClip, bench.Service.RequestClip(Clock.Now, TimeSpan.FromSeconds(30)));
        bench.Source.Buffer!.Dispose();
        bench.Source.Buffer = null;
        Assert.Equal(ClipRequestResult.NothingToClip, bench.Service.RequestClip(Clock.Now, TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public void Un_dossier_de_clips_inaccessible_utilise_le_secours()
    {
        using var bench = new Bench();
        bench.Writer.FailWhen = p => p.StartsWith(bench.Clips, StringComparison.Ordinal);
        using var feed = new LiveFeed(bench.Source.Buffer!);
        bench.Service.RequestClip(Clock.Now, TimeSpan.FromSeconds(15));
        bench.Finish();
        var saved = Assert.Single(bench.Saved);
        Assert.True(saved.FallbackFolder);
        Assert.StartsWith(bench.Rescue, saved.Path);
        Assert.Empty(Directory.GetFiles(bench.Clips, "*.partiel", SearchOption.AllDirectories));
    }

    [Fact]
    public void Une_sauvegarde_impossible_est_reprise_au_lancement_suivant()
    {
        using var folder = new TempFolder();
        string buffers = folder.Sub("tampon"), clips = folder.Sub("clips");
        var writer = new FakeWriter { FailWhen = _ => true };
        var options = new ClipOptions { MergeWindow = TimeSpan.Zero, RetryDelay = TimeSpan.Zero };

        var source = new FakeSource { Buffer = new ReplayBuffer(new DiskSegmentStorage(buffers), TimeSpan.FromSeconds(30)) };
        var journal = new ClipJournal(folder.Sub("attente"));
        int lastFrame;
        using (var service = new ClipService(source, writer, journal, () => clips, folder.Sub("secours"), options))
        {
            bool? willRetry = null;
            service.Failed += (_, retry) => willRetry = retry;
            using var feed = new LiveFeed(source.Buffer, "VALORANT");
            long press = Clock.Now;
            lastFrame = feed.FrameAt(press);
            service.RequestClip(press, TimeSpan.FromSeconds(15));
            Assert.True(service.WaitIdle(TimeSpan.FromSeconds(10)));
            Assert.True(willRetry);
        }
        source.Buffer.Dispose();

        // Nouveau lancement : le ménage épargne les segments réclamés.
        var pending = Assert.Single(journal.ReadAll());
        new DiskSegmentStorage(buffers).DeleteOrphans(pending.Segments.Select(Path.GetFullPath).ToHashSet());
        writer.FailWhen = null;
        using (var service = new ClipService(new FakeSource(), writer, journal, () => clips, folder.Sub("secours"), options))
        {
            ClipSaved? saved = null;
            service.Saved += s => saved = s;
            service.RecoverPending();
            Assert.NotNull(saved);
            Assert.True(saved.Recovered);
            Assert.Equal("VALORANT", saved.Game);
            Assert.InRange(FakeWriter.Frames(saved.Path)[^1], lastFrame - 1, lastFrame + 1);
        }
        Assert.Empty(journal.ReadAll());
        Assert.Empty(Directory.GetFiles(buffers));
    }

    [Fact]
    public void Un_redemarrage_de_l_encodeur_donne_deux_parties()
    {
        using var bench = new Bench();
        var buffer = bench.Source.Buffer!;
        long origin = Clock.Now - Clock.Seconds(100);
        buffer.BeginEpoch(Fake.Epoch("Jeu", origin));
        Fake.Feed(buffer, 0, 60 * 20);
        buffer.BeginEpoch(Fake.Epoch("Jeu", origin + Clock.Seconds(21)));
        Fake.Feed(buffer, 0, 60 * 10);
        bench.Source.IsLive = false;
        bench.Service.RequestClip(Clock.Now, TimeSpan.FromSeconds(25));
        bench.Finish();
        Assert.Equal(2, bench.Saved.Count);
        Assert.All(bench.Saved, s => Assert.Contains("sur 2", s.Path));
    }

    [Fact]
    public void Un_clip_ne_melange_pas_deux_jeux()
    {
        using var bench = new Bench();
        var buffer = bench.Source.Buffer!;
        long origin = Clock.Now - Clock.Seconds(100);
        buffer.BeginEpoch(Fake.Epoch("Ancien", origin));
        Fake.Feed(buffer, 0, 60 * 20);
        buffer.BeginEpoch(Fake.Epoch("Nouveau", origin + Clock.Seconds(21)));
        Fake.Feed(buffer, 0, 60 * 10);
        bench.Source.IsLive = false;
        bench.Service.RequestClip(Clock.Now, TimeSpan.FromSeconds(25));
        bench.Finish();
        Assert.Equal("Nouveau", Assert.Single(bench.Saved).Game);
    }

    [Fact]
    public void Une_capture_figee_n_empeche_pas_la_sauvegarde()
    {
        using var bench = new Bench();
        var buffer = bench.Source.Buffer!;
        buffer.BeginEpoch(Fake.Epoch(origin: Clock.Now - Clock.Seconds(20)));
        Fake.Feed(buffer, 0, 60 * 19);
        bench.Service.RequestClip(Clock.Now, TimeSpan.FromSeconds(15));
        bench.Finish();
        Assert.Equal(60 * 19 - 1, FakeWriter.Frames(Assert.Single(bench.Saved).Path)[^1]);
    }
}
