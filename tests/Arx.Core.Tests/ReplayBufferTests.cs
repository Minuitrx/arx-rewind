using Arx.Core.Clips;
using Arx.Core.Replay;
using Arx.Core.Util;

namespace Arx.Core.Tests;

public class ReplayBufferTests
{
    public static TheoryData<string> Modes => ["disque", "mémoire"];

    private static ISegmentStorage Storage(string mode, TempFolder folder) =>
        mode == "disque" ? new DiskSegmentStorage(folder.Path) : new MemorySegmentStorage();

    private static List<int> FramesIn(ReplayBuffer buffer, long from, long to)
    {
        using var lease = buffer.Lease(from, to);
        var content = ClipReader.Open(Assert.Single(lease.Slices), from, to);
        Assert.NotNull(content);
        return [.. content.Packets.Select(p => BitConverter.ToInt32(p.Payload.Span))];
    }

    [Theory, MemberData(nameof(Modes))]
    public void Un_clip_couvre_la_duree_demandee_et_commence_par_une_image_cle(string mode)
    {
        using var folder = new TempFolder();
        using var buffer = new ReplayBuffer(Storage(mode, folder), TimeSpan.FromSeconds(30));
        buffer.BeginEpoch(Fake.Epoch());
        Fake.Feed(buffer, 0, 60 * 90);

        long end = Fake.FrameTicks(60 * 90);
        var frames = FramesIn(buffer, end - Clock.Seconds(30), end);

        Assert.Equal(0, frames[0] % Fake.GopFrames);
        Assert.True(frames[0] <= 60 * 60);
        Assert.InRange(60 * 60 - frames[0], 0, Fake.GopFrames - 1);
        Assert.Equal(60 * 90 - 1, frames[^1]);
        Assert.Equal(Enumerable.Range(frames[0], frames.Count), frames);
    }

    [Theory, MemberData(nameof(Modes))]
    public void Le_tampon_reste_borne(string mode)
    {
        using var folder = new TempFolder();
        using var buffer = new ReplayBuffer(Storage(mode, folder), TimeSpan.FromSeconds(15));
        buffer.BeginEpoch(Fake.Epoch());
        Fake.Feed(buffer, 0, 60 * 600);
        Assert.InRange(buffer.StoredSeconds, 15, 15 + 2 + 8);
        if (mode == "disque") Assert.InRange(Directory.GetFiles(folder.Path).Length, 3, 8);
    }

    [Fact]
    public void Une_reservation_empeche_l_oubli_puis_le_permet()
    {
        using var folder = new TempFolder();
        using var buffer = new ReplayBuffer(new DiskSegmentStorage(folder.Path), TimeSpan.FromSeconds(15));
        buffer.BeginEpoch(Fake.Epoch());
        Fake.Feed(buffer, 0, 60 * 20);
        using (buffer.HoldFrom(Fake.FrameTicks(60 * 5)))
        {
            Fake.Feed(buffer, 60 * 20, 60 * 60);
            var frames = FramesIn(buffer, Fake.FrameTicks(60 * 5), Fake.FrameTicks(60 * 80));
            Assert.True(frames[0] <= 60 * 5);
        }
        Assert.InRange(buffer.StoredSeconds, 15, 25);
    }

    [Fact]
    public void Des_segments_reserves_survivent_a_l_effacement_du_tampon()
    {
        using var folder = new TempFolder();
        using var buffer = new ReplayBuffer(new DiskSegmentStorage(folder.Path), TimeSpan.FromSeconds(15));
        buffer.BeginEpoch(Fake.Epoch());
        Fake.Feed(buffer, 0, 600);
        var lease = buffer.Lease(0, Fake.FrameTicks(600));
        buffer.Clear();
        var content = ClipReader.Open(lease.Slices[0], 0, Fake.FrameTicks(600))!;
        Assert.Equal(600, content.Packets.Count());
        lease.Dispose();
        Assert.Empty(Directory.GetFiles(folder.Path));
    }

    [Fact]
    public void Un_segment_coupe_net_reste_lisible_jusqu_au_dernier_paquet_complet()
    {
        using var folder = new TempFolder();
        var storage = new DiskSegmentStorage(folder.Path);
        var segment = storage.Create(Fake.Epoch("VALORANT"));
        for (int i = 0; i < 100; i++) segment.Append(Fake.Header(i, 2000), Fake.Payload(i));
        segment.Seal();
        string cut = folder.Sub("coupe.arxseg");
        byte[] bytes;
        using (var source = new FileStream(segment.FilePath!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            bytes = new byte[source.Length];
            source.ReadExactly(bytes);
        }
        File.WriteAllBytes(cut, bytes[..^700]);

        var reopened = DiskSegmentStorage.OpenExisting(cut);
        Assert.Equal("VALORANT", reopened.Epoch.Game);
        Assert.Equal(99, reopened.ReadPackets(reopened.HeaderLength).Count());
        Assert.Equal(99 * 1500, reopened.EndPts);
        reopened.RemoveReference();
        Assert.False(File.Exists(cut));
    }

    private sealed class BreakingStorage : ISegmentStorage
    {
        private readonly MemorySegmentStorage _inner = new();
        public bool Broken { get; set; }
        public string Description => "fragile";
        public Segment Create(EpochInfo epoch) => Broken ? throw new IOException("Disque plein (simulé)") : _inner.Create(epoch);
        public void Dispose() => _inner.Dispose();
    }

    [Fact]
    public void Un_disque_plein_fait_basculer_en_memoire_sans_perdre_d_image()
    {
        var storage = new BreakingStorage();
        using var buffer = new ReplayBuffer(storage, TimeSpan.FromSeconds(30));
        Exception? reported = null;
        buffer.StorageFailed += e => reported = e;
        buffer.BeginEpoch(Fake.Epoch());
        Fake.Feed(buffer, 0, 600);
        storage.Broken = true;
        Fake.Feed(buffer, 600, 600);

        Assert.NotNull(reported);
        Assert.True(buffer.UsingFallback);
        Assert.Equal(Enumerable.Range(0, 1200), FramesIn(buffer, 0, Fake.FrameTicks(1200)));
    }

    [Fact]
    public void Apres_une_discontinuite_l_ecriture_reprend_a_une_image_cle()
    {
        using var buffer = new ReplayBuffer(new MemorySegmentStorage(), TimeSpan.FromSeconds(30));
        buffer.BeginEpoch(Fake.Epoch());
        Fake.Feed(buffer, 0, 130);
        buffer.MarkDiscontinuity();
        Fake.Feed(buffer, 131, 200);
        var frames = FramesIn(buffer, 0, Fake.FrameTicks(400));
        Assert.Equal(Enumerable.Range(0, 130).Concat(Enumerable.Range(240, 91)), frames);
    }

    [Fact]
    public void L_attente_se_termine_quand_l_instant_est_atteint_ou_que_la_capture_s_arrete()
    {
        using var buffer = new ReplayBuffer(new MemorySegmentStorage(), TimeSpan.FromSeconds(30));
        buffer.BeginEpoch(Fake.Epoch());
        var waiting = Task.Run(() => buffer.WaitUntil(Fake.FrameTicks(100), TimeSpan.FromSeconds(10)));
        Fake.Feed(buffer, 0, 101);
        Assert.True(waiting.Result);

        var stopped = Task.Run(() => buffer.WaitUntil(Fake.FrameTicks(1000), TimeSpan.FromSeconds(10)));
        buffer.EndEpoch();
        Assert.False(stopped.Result);
        Assert.False(buffer.WaitUntil(Fake.FrameTicks(1000), TimeSpan.Zero));
    }

    [Fact]
    public void Les_segments_orphelins_sont_supprimes_sauf_ceux_reclames()
    {
        using var folder = new TempFolder();
        var storage = new DiskSegmentStorage(folder.Path);
        string a = folder.Sub("a.arxseg"), b = folder.Sub("b.arxseg");
        File.WriteAllText(a, ""); File.WriteAllText(b, "");
        Assert.Equal(1, storage.DeleteOrphans(new HashSet<string> { Path.GetFullPath(b) }));
        Assert.False(File.Exists(a));
        Assert.True(File.Exists(b));
    }
}
