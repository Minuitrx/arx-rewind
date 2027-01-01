using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Arx.Core.Audio;
using Arx.Core.Config;
using Arx.Core.Library;
using Arx.Core.Voice;

namespace Arx.Core.Tests;

public class VoiceTests
{
    /// <summary>Mots qui se suivent sans pause ; « | » place un silence d'une demi-seconde.</summary>
    private static List<HeardWord> Say(string text)
    {
        var words = new List<HeardWord>();
        double at = 1;
        foreach (string word in text.Split(' '))
        {
            if (word == "|") { at += 0.5; continue; }
            words.Add(new HeardWord(word, at, at + 0.2));
            at += 0.22;
        }
        return words;
    }

    private static VoiceCommand? Hear(string text, bool french = true, params string[] custom) => new VoicePhrases(french, custom).Find(Say(text))?.Command;

    [Theory]
    [InlineData("arc clip ça", true, VoiceAction.Clip, 0)]
    [InlineData("arte clip les deux dernières minutes", true, VoiceAction.Clip, 120)]
    [InlineData("arcs clip les trente dernières secondes", true, VoiceAction.Clip, 30)]
    [InlineData("arc clip la dernière minute", true, VoiceAction.Clip, 60)]
    [InlineData("arc marque", true, VoiceAction.Mark, 0)]
    [InlineData("arc supprime le dernier", true, VoiceAction.DeleteLast, 0)]
    [InlineData("arcs clip that", false, VoiceAction.Clip, 0)]
    [InlineData("marx clip the last ten minutes", false, VoiceAction.Clip, 600)]
    [InlineData("c'est énorme | arc clip ça", true, VoiceAction.Clip, 0)]
    public void Les_commandes_sont_comprises(string text, bool french, VoiceAction action, int seconds) =>
        Assert.Equal(new VoiceCommand(action, seconds), Hear(text, french));

    [Theory]
    [InlineData("clip ça")]
    [InlineData("arc")]
    [InlineData("il a arc clip ça")]
    [InlineData("arc clip ça c'était")]
    [InlineData("arc [unk] clip ça")]
    [InlineData("arc clip les quarante dernières minutes")]
    public void Le_reste_ne_declenche_rien(string text) => Assert.Null(Hear(text));

    [Fact]
    public void Le_debut_de_la_phrase_est_rendu_pour_que_le_clip_s_arrete_avant()
    {
        var heard = new VoicePhrases(true, []).Find(Say("c'est | arc clip ça"));
        Assert.Equal(1.72, heard!.Value.Start, 3);
        Assert.Null(new VoicePhrases(true, []).Find([]));
    }

    [Fact]
    public void Les_phrases_personnelles_sont_nettoyees_et_comprises()
    {
        var phrases = new VoicePhrases(true, ["Arx, Garde ça !", "garde ça", "  ", "l’action"]);
        Assert.Equal(["garde ça", "l'action"], phrases.Custom);
        Assert.Equal(new VoiceCommand(VoiceAction.Clip), phrases.Find(Say("arc garde ça"))!.Value.Command);
        Assert.Contains("arc garde ça", JsonSerializer.Deserialize<string[]>(phrases.Grammar())!);
    }

    [Fact]
    public void Une_phrase_personnelle_ne_remplace_pas_une_commande() => Assert.Equal(new VoiceCommand(VoiceAction.No), Hear("arc non", true, "non"));

    [Fact]
    public void Une_commande_voyage_dans_un_message()
    {
        foreach (var command in new VoiceCommand[] { new(VoiceAction.Clip, 600), new(VoiceAction.Mark), new(VoiceAction.No) })
            Assert.Equal(command, VoiceCommand.Unpack(command.Pack()));
        Assert.Null(VoiceCommand.Unpack(0));
        Assert.Null(VoiceCommand.Unpack(99));
        Assert.Null(VoiceCommand.Unpack(new VoiceCommand(VoiceAction.Clip, 601).Pack()));
    }

    [Fact]
    public void La_reponse_du_moteur_est_lue_et_une_reponse_abimee_est_ignoree()
    {
        var words = VoskListener.Parse("""{"result":[{"conf":1.0,"end":0.5,"start":0.1,"word":"ça"}],"text":"ça"}"""u8);
        Assert.Equal([new HeardWord("ça", 0.1, 0.5)], words);
        Assert.Empty(VoskListener.Parse("""{"text":""}"""u8));
        Assert.Empty(VoskListener.Parse("{\"result\":["u8));
        Assert.Empty(VoskListener.Parse("""{"result":[{"word":"ça"}]}"""u8));
    }

    [Fact]
    public void Reglages_de_la_voix()
    {
        var settings = new Settings();
        Assert.False(settings.VoiceEnabled);
        Assert.Equal(settings.BufferSeconds, settings.KeptSeconds);
        var on = settings with { VoiceEnabled = true, BufferSeconds = 30 };
        Assert.Equal(300, on.KeptSeconds);
        Assert.Equal(600, (on with { BufferSeconds = 600 }).KeptSeconds);
        Assert.Equal(30, (on with { BufferMode = BufferMode.Memory }).KeptSeconds);

        Assert.True(settings.VoiceIsFrench(systemIsFrench: true));
        Assert.False((settings with { Language = UiLanguage.English }).VoiceIsFrench(true));
        Assert.True((settings with { Language = UiLanguage.English, VoiceLanguage = UiLanguage.French }).VoiceIsFrench(false));
    }

    [Fact]
    public void Un_repere_retrouve_sa_place_dans_le_clip()
    {
        using var folder = new TempFolder();
        var store = new MarkStore(Path.Combine(folder.Path, "sous", "reperes.json"));
        Assert.Empty(store.For("Jeu/a.mp4"));
        var start = new DateTime(2027, 1, 1, 20, 0, 0, DateTimeKind.Utc);
        store.Add(start.AddSeconds(-5), "Jeu");
        store.Add(start.AddSeconds(20.5), "Jeu");
        store.Add(start.AddSeconds(8), "Jeu");
        store.Add(start.AddSeconds(9), "Autre");
        Assert.Equal(2, store.Attach("Jeu/a.mp4", "Jeu", start, 30));
        Assert.Equal(0, store.Attach("Jeu/b.mp4", "Jeu", start.AddHours(1), 30));
        // Relu par l'interface, dans un autre programme.
        Assert.Equal([8, 20.5], new MarkStore(Path.Combine(folder.Path, "sous", "reperes.json")).For("Jeu/a.mp4"));
        Assert.Empty(store.For("Jeu/b.mp4"));
    }

    [Fact]
    public void Un_fichier_de_reperes_abime_ne_bloque_rien()
    {
        using var folder = new TempFolder();
        string path = Path.Combine(folder.Path, "reperes.json");
        File.WriteAllText(path, "{ abîmé");
        var store = new MarkStore(path);
        Assert.Empty(store.For("x"));
        store.Add(DateTime.UtcNow, "Jeu");
        Assert.Equal(1, store.Attach("x", "Jeu", DateTime.UtcNow.AddSeconds(-10), 20));
    }

    [Fact]
    public void Lecture_d_un_wav()
    {
        using var folder = new TempFolder();
        string path = Path.Combine(folder.Path, "a.wav");
        // Stéréo, avec un bloc inconnu de taille impaire avant le son.
        using (var w = new BinaryWriter(File.Create(path)))
        {
            w.Write("RIFF"u8); w.Write(0); w.Write("WAVE"u8);
            w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(16000); w.Write(64000); w.Write((short)4); w.Write((short)16);
            w.Write("LIST"u8); w.Write(3); w.Write(new byte[4]);
            w.Write("data"u8); w.Write(8); w.Write((short)16384); w.Write((short)0); w.Write((short)-32768); w.Write((short)-32768);
        }
        Assert.Equal([0.25f, -1f], WavFile.ReadMono(path, out int rate));
        Assert.Equal(16000, rate);
        File.WriteAllText(path, "pas un son");
        Assert.Throws<InvalidDataException>(() => WavFile.ReadMono(path, out _));
    }
}

/// <summary>Le vrai moteur, sur des phrases de synthèse. Il faut avoir lancé build/get-voix.sh.</summary>
public class VoiceEngineTests
{
    private static readonly string Root = FindRoot();
    private static readonly string Voice = Path.Combine(Root, "third_party", "voix");

    static VoiceEngineTests() => NativeLibrary.SetDllImportResolver(typeof(VoskModel).Assembly, Load);

    private static nint Load(string name, Assembly assembly, DllImportSearchPath? search) => name != "libvosk" ? 0 : OperatingSystem.IsWindows()
        ? NativeLibrary.Load(Path.Combine(Voice, "win64", "libvosk.dll"), assembly, DllImportSearchPath.UseDllDirectoryForDependencies | DllImportSearchPath.System32)
        : NativeLibrary.Load(Path.Combine(Voice, "linux64", "libvosk.so"));

    private static string FindRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "ArxRewind.slnx"))) folder = folder.Parent;
        return folder?.FullName ?? throw new DirectoryNotFoundException("Racine du dépôt introuvable.");
    }

    private static VoskModel Model(bool french)
    {
        // En intégration continue, l'absence du moteur est une erreur, pas une dispense.
        Assert.SkipUnless(Directory.Exists(Voice) || Environment.GetEnvironmentVariable("CI") is not null, "Moteur vocal absent : lance build/get-voix.sh.");
        return new VoskModel(Path.Combine(Voice, french ? "fr" : "en"));
    }

    private static List<VoiceCommand> Listen(VoskModel model, VoicePhrases phrases, string file, out double start)
    {
        float[] samples = WavFile.ReadMono(Path.Combine(Root, "tests", "donnees", "voix", file + ".wav"), out int rate);
        using var listener = new VoskListener(model, rate, phrases.Grammar());
        var found = new List<HeardCommand>();
        void Take(IReadOnlyList<HeardWord>? words)
        {
            if (words is not null && phrases.Find(words) is { } heard) found.Add(heard);
        }
        foreach (float[] block in new float[rate / 2].Concat(samples).Concat(new float[rate]).Chunk(rate / 25)) Take(listener.Feed(block));
        Take(listener.Finish());
        start = found.Count > 0 ? found[0].Start : double.NaN;
        return [.. found.Select(f => f.Command)];
    }

    [Fact]
    public void Le_francais_est_compris_par_le_vrai_moteur()
    {
        using var model = Model(french: true);
        var phrases = new VoicePhrases(true, ["garde ça"]);
        Assert.Equal([new VoiceCommand(VoiceAction.Clip)], Listen(model, phrases, "fr-clip", out double start));
        Assert.InRange(start, 0.3, 0.9);
        Assert.Equal([new VoiceCommand(VoiceAction.Clip, 120)], Listen(model, phrases, "fr-deux-minutes", out _));
        Assert.Equal([new VoiceCommand(VoiceAction.Mark)], Listen(model, phrases, "fr-marque", out _));
        Assert.Equal([new VoiceCommand(VoiceAction.DeleteLast)], Listen(model, phrases, "fr-supprime", out _));
        Assert.Equal([new VoiceCommand(VoiceAction.Yes)], Listen(model, phrases, "fr-oui", out _));
        Assert.Equal([new VoiceCommand(VoiceAction.No)], Listen(model, phrases, "fr-non", out _));
        Assert.Equal([new VoiceCommand(VoiceAction.Clip)], Listen(model, phrases, "fr-garde", out _));
        Assert.Empty(Listen(model, phrases, "fr-piege", out _));
        Assert.True(model.Knows("garde"));
        Assert.False(model.Knows("xyzbidule"));
    }

    [Fact]
    public void L_anglais_est_compris_par_le_vrai_moteur()
    {
        using var model = Model(french: false);
        var phrases = new VoicePhrases(false, []);
        Assert.Equal([new VoiceCommand(VoiceAction.Clip)], Listen(model, phrases, "en-clip", out _));
        Assert.Equal([new VoiceCommand(VoiceAction.Clip, 30)], Listen(model, phrases, "en-trente", out _));
        Assert.Empty(Listen(model, phrases, "en-piege", out _));
    }
}
