using System.Text.Json;
using Arx.Core.Clips;
using Arx.Core.Config;
using Arx.Core.Replay;
using Arx.Core.Util;

namespace Arx.Media.Tests;

public class MediaTests
{
    private static readonly EncoderCandidate OpenH264 =
        EncoderCatalog.Plan(VideoCodec.H264, EncoderChoice.Software, 0).Single(c => c.Name == "libopenh264");

    [Fact]
    public void Un_clip_tire_du_tampon_est_un_MP4_exact_a_l_image_pres()
    {
        using var session = new EncodedSession(OpenH264, 60 * 12);
        string path = Path.Combine(Path.GetTempPath(), $"arx é {Guid.NewGuid():N}.mp4");
        try
        {
            long from = Clock.Seconds(5), to = Clock.Seconds(11);
            using (var lease = session.Buffer.Lease(from, to))
            {
                var content = ClipReader.Open(lease.Slices.Single(), from, to)!;
                new Mp4ClipWriter().Write(content, path);
            }

            var numbers = Bench.DecodeNumbers(path);
            Assert.Equal(Enumerable.Range(240, 420), numbers); // image clé à 4 s, fin à 11 s

            var info = Bench.Probe(path);
            Assert.Equal("h264", info["codec_name"]);
            Assert.Equal("420", info["nb_read_packets"]);
            Assert.Equal("60/1", info["avg_frame_rate"]);
            Assert.Equal("bt709", info["color_space"]);
            Assert.Equal("tv", info["color_range"]);
            Assert.Equal(7.0, Bench.Double(info["duration"]), 0.02);

            var stamp = JsonSerializer.Deserialize(info["TAG:comment"], MediaJson.Default.ClipStamp)!;
            Assert.Equal("Élite : la revanche", stamp.Game);
            Assert.Equal(new DateTime(2026, 12, 31, 20, 15, 34, 250, DateTimeKind.Utc), stamp.StartUtc.ToUniversalTime());

            byte[] head = File.ReadAllBytes(path)[..4096];
            Assert.True(head.AsSpan().IndexOf("moov"u8) > 0, "L'index doit être au début du fichier");
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Un_enregistrement_interrompu_reste_lisible()
    {
        using var session = new EncodedSession(OpenH264, 60 * 6);
        string path = Path.GetTempFileName(), copy = Path.GetTempFileName();
        try
        {
            using (var file = new Mp4File(session.Epoch, session.Epoch.OriginUtc, path, Mp4Mode.Live))
            {
                foreach (var (header, data) in session.Packets) file.Write(header, data);
                // Copie pendant l'écriture : ce que laisserait un arrêt brutal.
                using (var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var target = File.Create(copy)) source.CopyTo(target);
                file.Finish();
            }
            Assert.Equal(Enumerable.Range(0, 360), Bench.DecodeNumbers(path));
            var partial = Bench.DecodeNumbers(copy);
            Assert.InRange(partial.Count, 120, 360);
            Assert.Equal(Enumerable.Range(0, partial.Count), partial);
        }
        finally { File.Delete(path); File.Delete(copy); }
    }

    [Fact]
    public void Les_en_tetes_se_retrouvent_dans_une_image_cle()
    {
        using var session = new EncodedSession(OpenH264, 5);
        byte[] extra = session.Encoder.ExtraData;
        Assert.NotEmpty(extra);
        byte[] sets = ParameterSets.Extract("h264", [.. extra, .. session.Packets[0].Data]);
        Assert.Equal(extra, sets);
        Assert.Empty(ParameterSets.Extract("h264", session.Packets[1].Data));
    }

    [Fact]
    public unsafe void Toutes_les_options_existent_dans_ce_FFmpeg()
    {
        Bench.Ready();
        var candidates = new[] { VideoCodec.H264, VideoCodec.Hevc, VideoCodec.Av1 }
            .SelectMany(c => new[] { EncoderCatalog.VendorAmd, EncoderCatalog.VendorNvidia, EncoderCatalog.VendorIntel }
                .SelectMany(v => EncoderCatalog.Plan(c, EncoderChoice.Auto, v)))
            .DistinctBy(c => c.Name).ToList();
        Assert.Equal(11, candidates.Count);
        var problems = new List<string>();
        foreach (var candidate in candidates)
        {
            var codec = FF.avcodec_find_encoder_by_name(candidate.Name);
            if (codec == null)
            {
                if (candidate.Name != "h264_mf" || OperatingSystem.IsWindows()) problems.Add($"{candidate.Name} absent");
                continue;
            }
            var context = FF.avcodec_alloc_context3(codec);
            foreach (var (name, value) in candidate.Options)
                if (FF.av_opt_set(context->priv_data, name, value, 0) < 0) problems.Add($"{candidate.Name} : {name}={value}");
            FF.avcodec_free_context(&context);
        }
        Assert.Empty(problems);
    }

    [Theory]
    [InlineData(EncoderCatalog.VendorAmd, "h264_amf", FrameTransfer.Direct3D11)]
    [InlineData(EncoderCatalog.VendorNvidia, "h264_nvenc", FrameTransfer.Direct3D11)]
    [InlineData(EncoderCatalog.VendorIntel, "h264_qsv", FrameTransfer.QuickSync)]
    [InlineData(0x1414u, "h264_nvenc", FrameTransfer.SystemMemory)]
    public void Le_GPU_qui_affiche_le_jeu_passe_en_premier(uint vendor, string first, FrameTransfer transfer)
    {
        var plan = EncoderCatalog.Plan(VideoCodec.H264, EncoderChoice.Auto, vendor);
        Assert.Equal((first, transfer), (plan[0].Name, plan[0].Transfer));
        Assert.Equal(["h264_mf", "libopenh264"], plan.TakeLast(2).Select(c => c.Name));
        Assert.Equal(plan.Count, plan.Distinct().Count());
    }

    [Fact]
    public void Un_format_indisponible_retombe_sur_H264_materiel()
    {
        var plan = EncoderCatalog.Plan(VideoCodec.Av1, EncoderChoice.Auto, EncoderCatalog.VendorAmd).Select(c => c.Name).ToList();
        Assert.True(plan.IndexOf("av1_amf") < plan.IndexOf("h264_amf"));
        Assert.True(plan.IndexOf("h264_amf") < plan.IndexOf("h264_mf"));
    }

    [Fact]
    public void Un_encodeur_inutilisable_echoue_proprement()
    {
        Bench.Ready();
        var nvenc = EncoderCatalog.Plan(VideoCodec.H264, EncoderChoice.Nvenc, 0)[0];
        var settings = new EncoderSettings { Width = 640, Height = 360, Fps = 60, Bitrate = 5_000_000 };
        Assert.Throws<FFmpegException>(() => VideoEncoder.Open(nvenc, settings, 0, (in PacketHeader _, ReadOnlySpan<byte> _) => { }));
    }

    [Fact]
    public unsafe void Une_capture_PNG_garde_ses_couleurs()
    {
        Bench.Ready();
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.png"), raw = path + ".rgb";
        byte[] bgra = new byte[32 * 16 * 4];
        for (int i = 0; i < 32 * 16; i++) { bgra[i * 4] = 31; bgra[i * 4 + 1] = 90; bgra[i * 4 + 2] = 255; }
        try
        {
            fixed (byte* p = bgra) PngFile.Write(path, p, 32 * 4, 32, 16);
            Bench.Run("ffmpeg", "-v", "error", "-y", "-i", path, "-pix_fmt", "rgb24", "-f", "rawvideo", raw);
            byte[] decoded = File.ReadAllBytes(raw);
            Assert.Equal(32 * 16 * 3, decoded.Length);
            Assert.Equal([255, 90, 31], decoded[..3]);
        }
        finally { File.Delete(path); File.Delete(raw); }
    }
}
