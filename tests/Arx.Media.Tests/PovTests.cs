using System.Globalization;
using Arx.Core.Editing;
using Arx.Core.Library;
using Arx.Core.Pov;
using Arx.Core.Replay;

namespace Arx.Media.Tests;

/// <summary>Deux joueurs, la même action : un éclair blanc d'une demi-seconde à 20 s, et deux voix qui passent par Discord.</summary>
public sealed class TwoPlayers : IDisposable
{
    public const double MineStart = 8, TheirStart = 11.4, Delay = 0.18, ClockError = 0.9;
    /// <summary>L'écart vrai : instant chez l'ami moins instant chez moi.</summary>
    public const double Truth = MineStart - TheirStart;
    public string Folder { get; } = Directory.CreateTempSubdirectory("arx-pov-").FullName;
    public FFmpegTool Tool { get; } = new(Path.Combine(Bench.Root, "third_party", $"ffmpeg-{Bench.Platform}", "bin"));
    public string Mine { get; }
    public string Theirs { get; }

    public TwoPlayers()
    {
        string A = Voice([("parole-toi", 10), ("fr-clip", 15), ("fr-deux-minutes", 21)]), B = Voice([("parole-discord", 12.5), ("fr-supprime", 18), ("fr-marque", 24.5)]);
        Mine = Clip("moi.mp4", "0x203040", MineStart, 24, A, B, DateTime.Parse("2027-01-01T12:00:08Z", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal), 3);
        Theirs = Clip("ami.mp4", "0x402020", TheirStart, 20, B, A, DateTime.Parse("2027-01-01T12:00:11.4Z", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal).AddSeconds(ClockError), 9);
    }

    private string Voice((string Name, double At)[] phrases)
    {
        string target = Path.Combine(Folder, $"{Guid.NewGuid():N}.wav");
        var inputs = phrases.SelectMany(p => new[] { "-i", Path.Combine(Bench.Root, "tests", "donnees", "voix", p.Name + ".wav") });
        string graph = string.Concat(phrases.Select((p, i) => $"[{i}]aresample=48000,adelay={(int)(p.At * 1000)}[p{i}];")) + string.Concat(phrases.Select((_, i) => $"[p{i}]")) + $"amix={phrases.Length}:normalize=0,apad=whole_dur=40";
        Bench.Run("ffmpeg", ["-v", "error", "-y", .. inputs, "-filter_complex", graph, "-ac", "1", target]);
        return target;
    }

    private string Clip(string name, string color, double start, double length, string mic, string friend, DateTime utc, int seed)
    {
        // Discord : comprimé en Opus, puis en retard.
        string opus = Path.Combine(Folder, $"{seed}.ogg"), target = Path.Combine(Folder, name);
        Bench.Run("ffmpeg", "-v", "error", "-y", "-i", friend, "-c:a", "libopus", "-b:a", "40k", "-application", "voip", opus);
        string s = FFmpegTool.Number(start), cut = $"atrim={s}:{FFmpegTool.Number(start + length)},asetpts=PTS-STARTPTS,aformat=sample_rates=48000:channel_layouts=stereo";
        string[] roles = ["mix", "game", "microphone", "chat"];
        Bench.Run("ffmpeg", ["-v", "error", "-y", "-f", "lavfi", "-i", $"color={color}:s=1280x720:r=60:d=40", "-f", "lavfi", "-i", $"anoisesrc=color=pink:a=0.08:r=48000:d=40:seed={seed}", "-i", mic, "-i", opus,
            "-filter_complex", $"[0]drawbox=0:0:iw:ih:white:fill:enable='between(t,20,20.5)',trim={s}:{FFmpegTool.Number(start + length)},setpts=PTS-STARTPTS[v];[2]{cut},asplit[m][m2];[3]adelay={(int)(Delay * 1000)},{cut},asplit[c][c2];[1]{cut},asplit[g][g2];[m2][c2][g2]amix=3:normalize=0[x]",
            "-map", "[v]", "-map", "[x]", "-map", "[g]", "-map", "[m]", "-map", "[c]", "-c:v", "libopenh264", "-b:v", "3M", "-g", "60", "-c:a", "aac",
            .. roles.SelectMany((r, i) => new[] { $"-metadata:s:a:{i}", $"handler_name=arx-{r}" }), "-metadata", $"comment={{\"arx\":1,\"startUtc\":\"{utc:O}\"}}", target]);
        return target;
    }

    public void Dispose() => Directory.Delete(Folder, true);
}

public sealed class PovTests(TwoPlayers players) : IClassFixture<TwoPlayers>
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
    private readonly PovSync _sync = new(players.Tool);

    private string Target() => Path.Combine(players.Folder, $"{Guid.NewGuid():N}.mp4");

    private double Light(string file, double at, string crop)
    {
        string raw = Target() + ".gray";
        Bench.Run("ffmpeg", "-v", "error", "-y", "-ss", FFmpegTool.Number(at), "-i", file, "-frames:v", "1", "-vf", $"crop={crop},format=gray", "-f", "rawvideo", raw);
        return File.ReadAllBytes(raw).Average(b => (double)b);
    }

    [Fact]
    public async Task Deux_clips_se_calent_par_les_voix_malgre_des_horloges_fausses()
    {
        var mine = await players.Tool.ProbeAsync(players.Mine, Cancel);
        var theirs = await players.Tool.ProbeAsync(players.Theirs, Cancel);
        var result = await _sync.RunAsync(players.Mine, mine, 0, mine.Seconds, players.Theirs, theirs, Cancel);
        Assert.Equal(SyncMethod.Voices, result.Method);
        Assert.InRange(result.Offset - TwoPlayers.Truth, -0.03, 0.03);
        Assert.InRange(result.Delay!.Value, 0.14, 0.24);

        // Sans aucune heure, ou avec une horloge fausse de dix minutes, le son suffit.
        foreach (var start in new DateTime?[] { null, theirs.StartUtc!.Value.AddMinutes(10) })
        {
            var blind = await _sync.RunAsync(players.Mine, mine, 4, 20, players.Theirs, theirs with { StartUtc = start }, Cancel);
            Assert.Equal(SyncMethod.Voices, blind.Method);
            Assert.InRange(blind.Offset - TwoPlayers.Truth, -0.03, 0.03);
        }
    }

    [Fact]
    public async Task Le_fichier_envoye_a_un_ami_reste_petit_et_se_cale_encore()
    {
        var theirs = await players.Tool.ProbeAsync(players.Theirs, Cancel);
        var project = new EditProject { Parts = [new EditPart { Path = players.Theirs, Media = theirs, In = 2, Out = 19, Speed = 0.5 }], Shape = FrameShape.Vertical };
        var sent = await new Exporter(players.Tool).RunAsync(project, Target(), new ExportSettings { MaxBytes = 2_000_000, ForFriend = true, ForceEncode = true, Player = "Nina \"N\"" }, cancel: Cancel);
        Assert.InRange(sent.Bytes, 100_000, 2_000_000);
        var media = await players.Tool.ProbeAsync(sent.Path, Cancel);
        Assert.Equal("Nina \"N\"", media.Player);
        Assert.InRange(media.Seconds, 16.9, 17.2);
        Assert.True(media.Width > media.Height);
        Assert.Equal([AudioRole.Mix, AudioRole.Game, AudioRole.Microphone, AudioRole.Chat], media.Audio.Select(a => a.Role));
        Assert.Equal(theirs.StartUtc!.Value.AddSeconds(2), media.StartUtc!.Value);
        var mine = await players.Tool.ProbeAsync(players.Mine, Cancel);
        var result = await _sync.RunAsync(players.Mine, mine, 0, mine.Seconds, sent.Path, media, Cancel);
        Assert.Equal(SyncMethod.Voices, result.Method);
        Assert.InRange(result.Offset - (TwoPlayers.Truth - 2), -0.03, 0.03);
    }

    [Theory]
    [InlineData(ViewLayout.Split, FrameShape.Original, "600:700:10:10", "600:700:670:10")]
    [InlineData(ViewLayout.Split, FrameShape.Vertical, "700:600:10:10", "700:600:10:670")]
    [InlineData(ViewLayout.Inset, FrameShape.Original, "600:300:10:10", "300:160:930:520")]
    public async Task Les_deux_vues_montrent_l_eclair_en_meme_temps(ViewLayout layout, FrameShape shape, string first, string second)
    {
        var mine = await players.Tool.ProbeAsync(players.Mine, Cancel);
        var theirs = await players.Tool.ProbeAsync(players.Theirs, Cancel);
        var part = new EditPart
        {
            Path = players.Mine, Media = mine, In = 1, Out = 15, View = new EditView(layout),
            Angles = [new EditAngle { Path = players.Theirs, Media = theirs, Offset = TwoPlayers.Truth }],
        };
        var project = new EditProject { Parts = [part], Shape = shape };
        Assert.False(project.CanCopy);
        var result = await new Exporter(players.Tool).RunAsync(project, Target(), new ExportSettings(), cancel: Cancel);
        Assert.InRange((await players.Tool.ProbeAsync(result.Path, Cancel)).Seconds, 13.9, 14.1);
        // L'éclair est à 20 s, le montage commence à 9 s. L'ami n'a commencé qu'à 11,4 s : son image est figée avant.
        foreach (var (at, bright) in new[] { (0.5, false), (10.9, false), (11.1, true), (11.4, true), (11.6, false) })
            foreach (string crop in new[] { first, second })
                Assert.True(Light(result.Path, at, crop) > 150 == bright, $"{at} s, {crop} : {Light(result.Path, at, crop):0}");
    }

    [Fact]
    public async Task Changer_de_camera_garde_le_son_du_clip_principal()
    {
        var mine = await players.Tool.ProbeAsync(players.Mine, Cancel);
        var theirs = await players.Tool.ProbeAsync(players.Theirs, Cancel);
        var angle = new EditAngle { Path = players.Theirs, Media = theirs, Offset = TwoPlayers.Truth, Masks = [new EditMask(new Arx.Core.Shield.Box(0, 0, 0.5, 0.5), 0, 20)] };
        var part = new EditPart { Path = players.Mine, Media = mine, In = 6, Out = 9, Angles = [angle] };
        var project = new EditProject { Parts = [part, part with { In = 9, Out = 14, View = new EditView(ViewLayout.Single, 1) }] };
        var result = await new Exporter(players.Tool).RunAsync(project, Target(), new ExportSettings(), cancel: Cancel);
        // Fond bleu chez moi, rouge chez l'ami : 0x203040 et 0x402020 n'ont pas la même clarté.
        Assert.True(Light(result.Path, 1, "iw:ih") > Light(result.Path, 5, "iw:ih") + 3);
        Assert.True(Light(result.Path, 6.2, "iw:ih") > 150);
        var media = await players.Tool.ProbeAsync(result.Path, Cancel);
        var own = SoundPrint.Of(await _sync.SamplesAsync(players.Mine, 0, 6, 8, Cancel));
        var made = SoundPrint.Of(await _sync.SamplesAsync(result.Path, 0, 0, media.Seconds, Cancel));
        Assert.InRange(SoundMatch.Find(own, made, 0, 2)!.Value.Lag, -0.03, 0.03);
    }

    [Fact]
    public async Task La_camera_suit_celui_qui_parle()
    {
        var mine = await players.Tool.ProbeAsync(players.Mine, Cancel);
        var theirs = await players.Tool.ProbeAsync(players.Theirs, Cancel);
        float[][] activity = [await _sync.ActivityAsync(players.Mine, mine, 0, 0, 20, Cancel), await _sync.ActivityAsync(players.Theirs, theirs, TwoPlayers.Truth, 0, 20, Cancel)];
        var shots = PovDirector.Cut(activity, 0, 20);
        Assert.Equal(0, shots[0].Start);
        Assert.Equal(20, shots[^1].End);
        Assert.All(shots.Zip(shots.Skip(1)), p => Assert.Equal(p.First.End, p.Second.Start));
        Assert.All(shots, s => Assert.True(s.End - s.Start >= 2.49));
        int At(double t) => shots.First(s => t >= s.Start && t < s.End).Camera;
        // Chez moi : ma voix à 2, 7 et 13 s. La sienne à 4,5, 10 et 16,5 s.
        Assert.Equal(0, At(2.5));
        Assert.Equal(1, At(11));
        Assert.Equal(0, At(14));
        Assert.Equal(1, At(17.5));
    }
}
