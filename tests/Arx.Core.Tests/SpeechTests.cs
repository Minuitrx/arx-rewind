using System.Net;
using System.Security.Cryptography;
using Arx.Core.Editing;
using Arx.Core.Library;
using Arx.Core.Replay;
using Arx.Core.Speech;

namespace Arx.Core.Tests;

public sealed class SpeechTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("arx-parole-").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    private static List<SpokenWord> Words(string text, double start = 0, AudioRole role = AudioRole.Microphone) =>
        [.. text.Split(' ').Select((w, i) => new SpokenWord(w, start + i * 0.3, start + i * 0.3 + 0.28, role))];

    private static Transcript Said(params List<SpokenWord>[] words) => new() { Words = [.. words.SelectMany(w => w)] };

    [Fact]
    public void Les_syllabes_deviennent_des_mots_avec_leur_ponctuation()
    {
        string[] tokens = [" Oh", " mais", " quel", " c", "lut", "ch", ",", " t", "'", "es", " un", " mon", "st", "re", " ", "!"];
        float[] times = [0.24f, 0.56f, 0.72f, 0.96f, 1.04f, 1.2f, 1.36f, 1.44f, 1.52f, 1.6f, 1.76f, 1.92f, 2.08f, 2.24f, 2.56f, 2.64f];
        var words = WordBuilder.FromTokens(tokens, times, 10, 13, AudioRole.Chat);
        Assert.Equal(["Oh", "mais", "quel", "clutch,", "t'es", "un", "monstre\u00A0!"], words.Select(w => w.Text));
        Assert.Equal(10.96, words[3].Start, 2);
        Assert.Equal(11.44, words[3].End, 2);
        Assert.All(words, w => Assert.True(w.End > w.Start && w.End <= 13 && w.Role == AudioRole.Chat));
        Assert.Empty(WordBuilder.FromTokens([], [], 0, 1, AudioRole.Mix));
    }

    [Theory]
    [InlineData("quel clutch")]
    [InlineData("QUEL CLUTCH !")]
    [InlineData("quel clu")]
    [InlineData("clutch, t'es un monstre")]
    [InlineData("es un monstre")]
    [InlineData("monstr")]
    [InlineData("quel cluch")]
    public void On_retrouve_la_phrase_et_son_instant(string query)
    {
        var said = Said(Words("Oh mais quel clutch, t'es un monstre !", 5), Words("ouais bien joué", 20, AudioRole.Chat));
        var match = Assert.Single(SpeechSearch.Find(said, query));
        Assert.InRange(match.Start, 5.5, 7);
        Assert.Contains("clutch", match.Quote);
        Assert.DoesNotContain("joué", match.Quote);
    }

    [Theory]
    [InlineData("clutch quel")]
    [InlineData("quel bien")]
    [InlineData("monstre ouais")]
    [InlineData("qu")]
    [InlineData("!")]
    [InlineData("")]
    public void Des_mots_disperses_ne_font_pas_une_phrase(string query) =>
        Assert.Empty(SpeechSearch.Find(Said(Words("Oh mais quel clutch, t'es un monstre", 5), Words("ouais bien joué", 7.2, AudioRole.Chat)), query));

    [Fact]
    public void La_citation_ne_deborde_pas_sur_la_phrase_voisine() =>
        Assert.Equal("Oh mais quel clutch, t'es un monstre !", SpeechSearch.Find(Said(Words("derrière toi. Oh mais quel clutch, t'es un monstre\u00A0! On y va")), "quel clutch")[0].Quote.Replace('\u00A0', ' '));

    [Fact]
    public void Chaque_passage_est_trouve_sans_tenir_compte_des_accents() =>
        Assert.Equal(2, SpeechSearch.Find(Said(Words("derrière toi vite derriere toi")), "derriere toi").Count);

    [Fact]
    public void Les_transcriptions_se_relisent_et_partent_avec_leur_clip()
    {
        var store = new TranscriptStore(_folder);
        Assert.Null(store.Get("Jeu/a.mp4"));
        store.Save("Jeu/a.mp4", Said(Words("été à l'aise")));
        store.Save("Jeu/b.mp4", new Transcript());
        var fresh = new TranscriptStore(_folder);
        Assert.Equal("été", fresh.Get("Jeu/a.mp4")!.Words[0].Text);
        Assert.Equal(AudioRole.Microphone, fresh.Get("Jeu/a.mp4")!.Words[0].Role);
        // Écouté, mais personne ne parle : ce n'est pas « jamais écouté ».
        Assert.NotNull(fresh.Get("Jeu/b.mp4"));
        fresh.Keep(["Jeu/a.mp4"]);
        Assert.Single(Directory.GetFiles(_folder));
        fresh.Forget("Jeu/a.mp4");
        Assert.Empty(Directory.GetFiles(_folder));
        File.WriteAllText(Path.Combine(_folder, "x.json"), "{");
        Assert.Null(new TranscriptStore(_folder).Get("Jeu/a.mp4"));
    }

    [Fact]
    public void Une_correction_garde_les_instants()
    {
        var phrases = TranscriptEdit.Phrases(Said(Words("Attention au snippet. Il arrive", 2), Words("où ça", 2.1, AudioRole.Chat)));
        Assert.Equal(3, phrases.Count);
        var same = TranscriptEdit.Replace(phrases[0], "Attention au sniper.");
        Assert.Equal(phrases[0].Select(w => w.Start), same.Select(w => w.Start));
        Assert.Equal("sniper.", same[2].Text);
        var longer = TranscriptEdit.Replace(phrases[0], "Attention au sniper sur le toit");
        Assert.Equal(6, longer.Length);
        Assert.Equal(phrases[0][0].Start, longer[0].Start, 6);
        Assert.Equal(phrases[0][^1].End, longer[^1].End, 6);
        Assert.Empty(TranscriptEdit.Replace(phrases[0], "  "));
    }

    // Sous-titres

    private static MediaInfo Media => new() { Seconds = 30, Width = 1920, Height = 1080, Fps = 60, VideoCodec = "h264", Audio = [] };

    private EditProject Project(params EditPart[] parts) => new() { Parts = parts, SubtitleFolder = _folder };

    [Fact]
    public void Les_sous_titres_suivent_les_coupes_et_le_ralenti()
    {
        var words = Words("un deux trois quatre", 10);
        var project = Project(
            new EditPart { Path = "a", Media = Media, In = 0, Out = 2 },
            new EditPart { Path = "a", Media = Media, In = 10.25, Out = 11, Speed = 0.5, Words = words });
        // « un » est presque entièrement coupé. « deux » est dit 0,05 s après la coupe, à demi-vitesse.
        var moved = SubtitleScript.Retime(project);
        Assert.Equal(["deux", "trois"], moved.Take(2).Select(w => w.Text));
        Assert.Equal(2.1, moved[0].Start, 3);
        Assert.Equal(2.7, moved[1].Start, 3);
        Assert.True(project.HasSubtitles);
        Assert.False(Project(new EditPart { Path = "a", Media = Media, In = 0, Out = 9, Words = words }).HasSubtitles);
        Assert.False(Project(new EditPart { Path = "a", Media = Media, In = 9, Out = 20, Words = words }).CanCopy);
    }

    [Fact]
    public void Les_lignes_restent_courtes_et_separent_les_voix()
    {
        var lines = SubtitleScript.Lines([.. Words("Regarde le but que je viens de mettre, c'est n'importe quoi. Bien joué"), .. Words("arrête", 1, AudioRole.Chat)], 20);
        Assert.All(lines, l => Assert.True(string.Join(' ', l.Words.Select(w => w.Text)).Length <= 20));
        Assert.All(lines, l => Assert.Single(l.Words.Select(w => w.Role).Distinct()));
        Assert.Contains(lines, l => l.Words[0].Text == "Bien");
    }

    [Fact]
    public void Le_script_allume_un_mot_a_la_fois_et_neutralise_les_accolades()
    {
        var part = new EditPart { Path = "a", Media = Media, In = 0, Out = 20, Words = Words(@"salut {\b1}toi", 61.5 - 60) };
        string script = SubtitleScript.Build(Project(part), 1920, 1080, 0);
        var events = script.Split('\n').Where(l => l.StartsWith("Dialogue:")).ToArray();
        Assert.Equal(2, events.Length);
        Assert.StartsWith("Dialogue: 0,0:00:01.50,0:00:01.80,Microphone,", events[0]);
        Assert.All(events, e => Assert.Equal(1, e.Split("\\t(0,90").Length - 1));
        Assert.DoesNotContain("{\\b1}", script);
        // Lecture commencée au milieu : ce qui est passé n'est plus écrit.
        string middle = Assert.Single(SubtitleScript.Build(Project(part), 1920, 1080, 1.85).Split('\n'), l => l.StartsWith("Dialogue:"));
        Assert.DoesNotContain("\\t(", middle);
    }

    // Téléchargement du modèle

    private sealed class Server(byte[] file, int cutAt = int.MaxValue) : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Requests++;
            int from = (int)(request.Headers.Range?.Ranges.First().From ?? 0);
            byte[] body = file[from..Math.Min(file.Length, Requests == 1 ? cutAt : file.Length)];
            var response = new HttpResponseMessage(from > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
            if (from > 0) response.Content.Headers.ContentRange = new System.Net.Http.Headers.ContentRangeHeaderValue(from, file.Length - 1, file.Length);
            return Task.FromResult(response);
        }
    }

    /// <summary>Une petite archive aux mêmes noms que la vraie, avec un chemin piégé.</summary>
    private static byte[] Archive(bool complete = true)
    {
        using var packed = new MemoryStream();
        using (var bzip = new SharpCompress.Compressors.BZip2.BZip2Stream(packed, SharpCompress.Compressors.CompressionMode.Compress, false))
        using (var tar = new System.Formats.Tar.TarWriter(bzip, leaveOpen: true))
            foreach (string name in SpeechModel.Files.Skip(complete ? 0 : 1).Select(f => "modele/" + f).Append("../../piege.txt"))
                tar.WriteEntry(new System.Formats.Tar.UstarTarEntry(System.Formats.Tar.TarEntryType.RegularFile, name) { DataStream = new MemoryStream(RandomNumberGenerator.GetBytes(3000)) });
        return packed.ToArray();
    }

    private SpeechModel Model(byte[] file, string? sha = null) =>
        new(Path.Combine(_folder, "m"), new SpeechModelSource(new Uri("https://exemple.test/m"), file.Length, sha ?? Convert.ToHexString(SHA256.HashData(file))));

    [Fact]
    public async Task Un_telechargement_coupe_reprend_ou_il_s_etait_arrete()
    {
        byte[] file = Archive();
        var model = Model(file);
        var server = new Server(file, cutAt: 5000);
        using var client = new HttpClient(server);
        await Assert.ThrowsAsync<IOException>(() => model.InstallAsync(client, cancel: TestContext.Current.CancellationToken));
        Assert.False(model.IsReady);
        await model.InstallAsync(client, cancel: TestContext.Current.CancellationToken);
        Assert.True(model.IsReady);
        Assert.Equal(2, server.Requests);
        Assert.Equal(3000, new FileInfo(Path.Combine(model.Folder, "tokens.txt")).Length);
        Assert.Empty(Directory.GetFiles(_folder, "piege.txt", SearchOption.AllDirectories));
        model.Remove();
        Assert.False(model.IsReady);
    }

    [Fact]
    public async Task Un_fichier_different_ou_incomplet_est_refuse()
    {
        byte[] file = Archive();
        var wrong = Model(file, sha: new string('0', 64));
        using var client = new HttpClient(new Server(file));
        await Assert.ThrowsAsync<InvalidDataException>(() => wrong.InstallAsync(client, cancel: TestContext.Current.CancellationToken));
        Assert.False(wrong.IsReady);
        Assert.Empty(Directory.GetFiles(_folder, "*.partiel", SearchOption.AllDirectories));
        byte[] partial = Archive(complete: false);
        using var other = new HttpClient(new Server(partial));
        await Assert.ThrowsAsync<InvalidDataException>(() => Model(partial).InstallAsync(other, cancel: TestContext.Current.CancellationToken));
    }
}
