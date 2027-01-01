using Arx.Core.Config;
using Arx.Core.Editing;
using Arx.Core.Library;
using Arx.Core.Replay;
using Arx.Core.Shield;
using Arx.Core.Speech;

namespace Arx.Media.Tests;

/// <summary>Un vrai clip numéroté image par image, avec trois pistes reconnaissables à leur note.</summary>
public sealed class SampleClip : IDisposable
{
    public string Folder { get; } = Directory.CreateTempSubdirectory("arx-montage-").FullName;
    public string Path { get; }
    public FFmpegTool Tool { get; } = new(System.IO.Path.Combine(Bench.Root, "third_party", $"ffmpeg-{Bench.Platform}", "bin"));
    public MediaInfo Media { get; }

    public SampleClip()
    {
        Path = System.IO.Path.Combine(Folder, "Jeu 2026-12-31 10-00-00.mp4");
        var h264 = EncoderCatalog.Plan(VideoCodec.H264, EncoderChoice.Software, 0).Single(c => c.Name == "libopenh264");
        using var session = new EncodedSession(h264, 60 * 10);
        var streams = new List<StreamInfo>(session.Epoch.Streams);
        var packets = new List<(PacketHeader Header, byte[] Data)>(session.Packets);
        (AudioRole Role, double Hertz)[] tracks = [(AudioRole.Mix, 300), (AudioRole.Game, 500), (AudioRole.Microphone, 900), (AudioRole.Chat, 1500)];
        for (int t = 0; t < tracks.Length; t++)
        {
            using var encoder = new AudioEncoder((byte)(t + 1), 128_000, (in PacketHeader h, ReadOnlySpan<byte> d) => packets.Add((h, d.ToArray())));
            streams.Add(new StreamInfo { Kind = StreamKind.Audio, Codec = "aac", SampleRate = 48000, Channels = 2, Role = tracks[t].Role, ExtraData = encoder.ExtraData });
            var block = new float[2048];
            for (long start = 0; start < 480_000; start += 1024)
            {
                for (int i = 0; i < 1024; i++) block[2 * i] = block[2 * i + 1] = (float)(0.2 * Math.Sin(2 * Math.PI * tracks[t].Hertz * (start + i) / 48000));
                encoder.Encode(block, start);
            }
            encoder.Flush();
        }
        using (var file = new Mp4File(session.Epoch with { Streams = [.. streams] }, session.Epoch.OriginUtc, Path, Mp4Mode.Clip))
        {
            foreach (var (header, data) in packets.OrderBy(p => p.Header.Dts)) file.Write(header, data);
            file.Finish();
        }
        Media = Tool.ProbeAsync(Path).GetAwaiter().GetResult();
    }

    public EditPart Part(double from, double to, double speed = 1) => new() { Path = Path, Media = Media, In = from, Out = to, Speed = speed };

    public double Level(string file, int track, double hertz)
    {
        string raw = System.IO.Path.Combine(Folder, $"{Guid.NewGuid():N}.f32");
        Bench.Run("ffmpeg", "-v", "error", "-y", "-i", file, "-map", $"0:a:{track}", "-af", "pan=mono|c0=c0", "-ar", "48000", "-f", "f32le", raw);
        byte[] bytes = File.ReadAllBytes(raw);
        var samples = new float[bytes.Length / 4];
        Buffer.BlockCopy(bytes, 0, samples, 0, samples.Length * 4);
        double re = 0, im = 0;
        int from = samples.Length / 4, count = samples.Length / 2;
        for (int i = 0; i < count; i++)
        {
            double angle = 2 * Math.PI * hertz * i / 48000;
            re += samples[from + i] * Math.Cos(angle);
            im += samples[from + i] * Math.Sin(angle);
        }
        return 2 * Math.Sqrt(re * re + im * im) / count;
    }

    public void Dispose() => Directory.Delete(Folder, true);
}

public class EditingTests(SampleClip clip) : IClassFixture<SampleClip>
{
    private readonly Exporter _exporter = new(clip.Tool);
    private string Target() => Path.Combine(clip.Folder, $"{Guid.NewGuid():N}.mp4");

    [Fact]
    public void La_fiche_d_un_clip_est_complete()
    {
        Assert.Equal((640, 360), (clip.Media.Width, clip.Media.Height));
        Assert.Equal(60, clip.Media.Fps, 0.01);
        Assert.Equal(10, clip.Media.Seconds, 0.05);
        Assert.Equal([AudioRole.Mix, AudioRole.Game, AudioRole.Microphone, AudioRole.Chat], clip.Media.Audio.Select(a => a.Role));
        Assert.Equal(new DateTime(2026, 12, 31, 20, 15, 30, 250, DateTimeKind.Utc), clip.Media.StartUtc);
    }

    /// <summary>Contraste d'un rectangle de l'image à un instant donné : presque nul, il n'y a plus rien à lire.</summary>
    private double Contrast(string file, double time, int x, int y, int w, int h)
    {
        string raw = Target() + ".gray";
        Bench.Run("ffmpeg", "-v", "error", "-y", "-ss", FFmpegTool.Number(time), "-i", file, "-frames:v", "1", "-vf", $"crop={w}:{h}:{x}:{y}", "-pix_fmt", "gray", "-f", "rawvideo", raw);
        byte[] pixels = File.ReadAllBytes(raw);
        Assert.Equal(w * h, pixels.Length);
        double mean = pixels.Average(p => (double)p);
        return Math.Sqrt(pixels.Average(p => (p - mean) * (p - mean)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Une_zone_cachee_est_illisible_au_bon_moment_et_nulle_part_ailleurs(double speed)
    {
        // Des traits fins comme ceux d'une lettre.
        string source = Target();
        Bench.Run("ffmpeg", "-v", "error", "-y", "-f", "lavfi", "-i", "color=gray:s=640x360:r=30:d=8,geq=lum='if(lt(mod(X,8),4),30,220)':cb=128:cr=128", "-c:v", "libopenh264", "-b:v", "8M", "-g", "30", source);
        var media = await clip.Tool.ProbeAsync(source);
        var part = new EditPart { Path = source, Media = media, In = 1, Out = 7, Speed = speed, Masks = [new EditMask(new Box(0.25, 0.4, 0.25, 0.1), 3, 5)] };
        var result = await _exporter.RunAsync(new EditProject { Parts = [part] }, Target(), new ExportSettings());
        Assert.False(result.Copied);
        double At(double inSource) => (inSource - 1) / speed;
        Assert.InRange(Contrast(result.Path, At(4), 160, 144, 160, 36), 0, 6);
        Assert.InRange(Contrast(result.Path, At(3.2), 160, 144, 160, 36), 0, 6);
        Assert.True(Contrast(result.Path, At(2.6), 160, 144, 160, 36) > 60);
        Assert.True(Contrast(result.Path, At(5.4), 160, 144, 160, 36) > 60);
        Assert.True(Contrast(result.Path, At(4), 340, 144, 160, 36) > 60);
        Assert.True(Contrast(result.Path, At(4), 160, 190, 160, 36) > 60);
    }

    [Fact]
    public async Task Plusieurs_zones_jusqu_aux_bords_s_exportent_dans_chaque_cadrage()
    {
        EditMask[] masks = [new(new Box(0.9, 0.95, 0.1, 0.05), 0, 10), new(new Box(0, 0, 0.001, 0.001), 0, 10), new(new Box(0, 0, 1, 1), 2.5, 2.8)];
        foreach (var shape in Enum.GetValues<FrameShape>())
        {
            var project = new EditProject { Parts = [clip.Part(2, 3) with { Masks = masks }], Shape = shape };
            Assert.Equal(1, (await clip.Tool.ProbeAsync((await _exporter.RunAsync(project, Target(), new ExportSettings())).Path)).Seconds, 0.1);
        }
    }

    [Theory]
    [InlineData(FrameShape.Original)]
    [InlineData(FrameShape.Vertical)]
    public async Task Les_sous_titres_sont_dessines_au_bon_moment(FrameShape shape)
    {
        string source = Target();
        Bench.Run("ffmpeg", "-v", "error", "-y", "-f", "lavfi", "-i", "color=0x101010:s=1280x720:r=30:d=6", "-c:v", "libopenh264", "-b:v", "3M", "-g", "30", source);
        var media = await clip.Tool.ProbeAsync(source);
        SpokenWord[] words = [new("Quel", 2, 2.4, AudioRole.Microphone), new("clutch\u00A0!", 2.4, 3, AudioRole.Microphone)];
        // Un dossier accentué, avec une apostrophe : le nom d'une session Windows peut être ainsi.
        string folder = Path.Combine(clip.Folder, "l'été à deux");
        Directory.CreateDirectory(folder);
        string font = Path.Combine(Bench.Root, "tests", "donnees", "Inter-Bold.ttf");
        File.Copy(font, Path.Combine(folder, "Inter-Bold.ttf"), overwrite: true);
        var project = new EditProject { Parts = [new EditPart { Path = source, Media = media, In = 0.5, Out = 5.5, Words = words }], Shape = shape, SubtitleFolder = folder };
        var result = await _exporter.RunAsync(project, Target(), new ExportSettings());
        int top = (int)(result.Height * 0.6) & ~1, height = (int)(result.Height * 0.38) & ~1;
        Assert.InRange(Contrast(result.Path, 1, 0, top, result.Width, height), 0, 3);
        Assert.True(Contrast(result.Path, 2, 0, top, result.Width, height) > 8);
        Assert.InRange(Contrast(result.Path, 4, 0, top, result.Width, height), 0, 3);
        Assert.InRange(Contrast(result.Path, 2, 0, 0, result.Width, top / 2), 0, 3);
    }

    [Fact]
    public async Task La_musique_accompagne_le_montage_puis_s_eteint()
    {
        // 700 Hz jusqu'à 20 s, 1900 Hz ensuite : le départ choisi se vérifie à l'oreille du test.
        string music = Path.Combine(clip.Folder, "l'été.m4a");
        Bench.Run("ffmpeg", "-v", "error", "-y", "-f", "lavfi", "-i", "aevalsrc='0.3*sin(2*PI*if(lt(t,20),700,1900)*t)':s=48000:d=60", "-c:a", "aac", music);
        Assert.InRange(await clip.Tool.SoundSecondsAsync(music), 59.9, 60.2);
        var project = new EditProject { Parts = [clip.Part(1, 5), clip.Part(6, 10)], Music = new EditMusic(music, 25, 0.5) };
        Assert.False((project with { Parts = [clip.Part(1, 5)] }).CanCopy);
        var result = await _exporter.RunAsync(project, Target(), new ExportSettings());
        var media = await clip.Tool.ProbeAsync(result.Path);
        Assert.InRange(media.Seconds, 7.9, 8.15);
        Assert.InRange(clip.Level(result.Path, 0, 1900), 0.1, 0.2);
        Assert.InRange(clip.Level(result.Path, 0, 700), 0, 0.01);
        Assert.True(clip.Level(result.Path, 0, 300) > 0.1); // le son du clip reste là
        // Coupé, le clip laisse la musique seule : on voit alors son fondu.
        var silent = await _exporter.RunAsync(project with { Volumes = new Dictionary<AudioRole, double> { [AudioRole.Mix] = 0, [AudioRole.Game] = 0, [AudioRole.Microphone] = 0, [AudioRole.Chat] = 0 } }, Target(), new ExportSettings());
        float[] levels = await clip.Tool.LevelsAsync(silent.Path, 0, 0.25);
        Assert.True(levels[28] < levels[16] * 0.75 && levels[30] < levels[16] * 0.45, string.Join(' ', levels.Select(l => l.ToString("0.000"))));
        // La lecture reprise au milieu entend la même musique, au même instant.
        var late = FilterGraph.Build(project, 640, 360, 30, video: false, audio: true, from: 5);
        Assert.Equal(["-ss", "30", "-t", "3", "-i", music], late.Inputs.TakeLast(6));
    }

    [Fact]
    public async Task Une_simple_coupe_recopie_les_images_et_reste_exacte()
    {
        var project = new EditProject { Parts = [clip.Part(3.5, 7.25)] };
        Assert.True(project.CanCopy);
        var result = await _exporter.RunAsync(project, Target(), new ExportSettings());
        Assert.True(result.Copied);
        var numbers = Bench.DecodeNumbers(result.Path);
        Assert.InRange(numbers[0], 209, 211);
        Assert.InRange(numbers[^1], 433, 436);
        Assert.Equal(4, (await clip.Tool.ProbeAsync(result.Path)).Audio.Length);
    }

    [Fact]
    public async Task Fusion_et_ralenti_gardent_l_ordre_et_la_duree()
    {
        var project = new EditProject { Parts = [clip.Part(8, 9), clip.Part(1, 2, speed: 0.5)] };
        Assert.False(project.CanCopy);
        Assert.Equal(3, project.Seconds);
        var result = await _exporter.RunAsync(project, Target(), new ExportSettings());
        var numbers = Bench.DecodeNumbers(result.Path);
        Assert.InRange(numbers.Count, 178, 182);
        Assert.InRange(numbers[0], 479, 481);
        Assert.InRange(numbers[59], 538, 540);
        Assert.InRange(numbers[62], 60, 62);
        Assert.InRange(numbers[^1], 118, 120);
        Assert.Equal(3, (await clip.Tool.ProbeAsync(result.Path)).Seconds, 0.1);
    }

    [Fact]
    public async Task Couper_le_micro_ne_laisse_que_les_autres_pistes()
    {
        var project = new EditProject
        {
            Parts = [clip.Part(1, 5)],
            Volumes = new Dictionary<AudioRole, double> { [AudioRole.Microphone] = 0, [AudioRole.Chat] = 0.5 },
        };
        Assert.False(project.CanCopy);
        var result = await _exporter.RunAsync(project, Target(), new ExportSettings());
        Assert.InRange(clip.Level(result.Path, 0, 500), 0.18, 0.21);
        Assert.InRange(clip.Level(result.Path, 0, 1500), 0.08, 0.11);
        Assert.InRange(clip.Level(result.Path, 0, 900), 0, 0.005);
        Assert.InRange(clip.Level(result.Path, 0, 300), 0, 0.005);
    }

    [Theory]
    [InlineData(FrameFill.Crop)]
    [InlineData(FrameFill.Blur)]
    public async Task Le_format_vertical_a_la_bonne_taille(FrameFill fill)
    {
        var project = new EditProject { Parts = [clip.Part(1, 2)], Shape = FrameShape.Vertical, Fill = fill, CropX = 0.8 };
        var result = await _exporter.RunAsync(project, Target(), new ExportSettings());
        var media = await clip.Tool.ProbeAsync(result.Path);
        Assert.Equal((720, 1280), (media.Width, media.Height));
    }

    [Fact]
    public async Task L_export_compresse_reste_sous_la_taille_demandee()
    {
        var project = new EditProject { Parts = [clip.Part(0, 10)] };
        var progress = new List<double>();
        var result = await _exporter.RunAsync(project, Target(), new ExportSettings { MaxBytes = 500_000, ForceEncode = true }, new Reporter(progress));
        Assert.True(result.Bytes <= 500_000, $"{result.Bytes} octets");
        Assert.True(result.Bytes > 200_000, $"Trop compressé : {result.Bytes} octets");
        Assert.Equal(1, progress[^1]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _exporter.RunAsync(project, Target(), new ExportSettings { MaxBytes = 60_000, ForceEncode = true }));
    }

    [Fact]
    public async Task Un_texte_apparait_seulement_pendant_son_intervalle()
    {
        string overlay = Path.Combine(clip.Folder, "texte.png");
        Bench.Run("ffmpeg", "-v", "error", "-y", "-f", "lavfi", "-i", "color=white:s=640x360,format=rgba", "-frames:v", "1", overlay);
        var project = new EditProject { Parts = [clip.Part(0, 3)], Overlays = [new EditOverlay(overlay, 1, 2)] };
        var result = await _exporter.RunAsync(project, Target(), new ExportSettings());
        var numbers = Bench.DecodeNumbers(result.Path);
        Assert.Equal(180, numbers.Count, 2.0);
        Assert.Equal(65535, numbers[90]); // tout blanc : toutes les bandes de la mire sont allumées
        Assert.Equal(30, numbers[30]);
        Assert.Equal(150, numbers[150]);
    }

    [Fact]
    public async Task Vignettes_et_forme_d_onde()
    {
        string strip = Path.Combine(clip.Folder, "bande.jpg");
        await clip.Tool.MakeStripAsync(clip.Path, clip.Media.Seconds, 8, 160, 90, strip);
        Assert.Equal("1280,90", Bench.Run("ffprobe", "-v", "error", "-show_entries", "stream=width,height", "-of", "csv=p=0", strip).Trim());
        float[] wave = await clip.Tool.WaveformAsync(clip.Path, 1, 100, clip.Media.Seconds);
        Assert.All(wave[2..98], v => Assert.InRange(v, 0.15f, 0.25f));
    }

    [Fact]
    public async Task Un_export_annule_ne_laisse_aucun_fichier()
    {
        string target = Target();
        using var cancel = new CancellationTokenSource(150);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _exporter.RunAsync(
            new EditProject { Parts = [clip.Part(0, 10), clip.Part(0, 10), clip.Part(0, 10)], Shape = FrameShape.Vertical, Fill = FrameFill.Blur }, target, new ExportSettings(), cancel: cancel.Token));
        Assert.Empty(Directory.GetFiles(clip.Folder, Path.GetFileName(target) + "*"));
    }

    private sealed class Reporter(List<double> values) : IProgress<double>
    {
        public void Report(double value) => values.Add(value);
    }
}
