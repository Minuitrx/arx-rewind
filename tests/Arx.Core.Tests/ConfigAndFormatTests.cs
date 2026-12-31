using Arx.Core.Capture;
using Arx.Core.Clips;
using Arx.Core.Config;
using Arx.Core.Games;
using Arx.Core.Util;

namespace Arx.Core.Tests;

public class ConfigAndFormatTests
{
    [Fact]
    public void Les_reglages_survivent_a_un_aller_retour()
    {
        using var folder = new TempFolder();
        string path = folder.Sub("reglages.json");
        var store = new SettingsStore(path);
        store.Update(s => s with { BufferSeconds = 120, ClipHotkey = "Ctrl+F6", CustomGames = [new CustomGame { Exe = "a.exe", Name = "A" }] });
        var again = new SettingsStore(path).Current;
        Assert.Equal(120, again.BufferSeconds);
        Assert.Equal("Ctrl+F6", again.ClipHotkey);
        Assert.Equal("A", Assert.Single(again.CustomGames).Name);
    }

    [Fact]
    public void Des_valeurs_absurdes_sont_corrigees()
    {
        using var folder = new TempFolder();
        string path = folder.Sub("reglages.json");
        File.WriteAllText(path, """{ "bufferSeconds": 99999, "fps": 17, "clipHotkey": "???", "maxHeight": -5, "customGames": null }""");
        var settings = new SettingsStore(path).Current;
        Assert.Equal(600, settings.BufferSeconds);
        Assert.Equal(60, settings.Fps);
        Assert.Equal("F8", settings.ClipHotkey);
        Assert.Equal(480, settings.MaxHeight);
        Assert.Empty(settings.CustomGames);
    }

    [Fact]
    public void Un_fichier_casse_est_mis_de_cote()
    {
        using var folder = new TempFolder();
        string path = folder.Sub("reglages.json");
        File.WriteAllText(path, "{ pas du json");
        Assert.Equal(30, new SettingsStore(path).Current.BufferSeconds);
        Assert.True(File.Exists(path + ".illisible"));
    }

    [Theory]
    [InlineData(1920, 1080, 1440, VideoCodec.H264, 1920, 1080)]
    [InlineData(2560, 1440, 1080, VideoCodec.H264, 1920, 1080)]
    [InlineData(3840, 2160, 1440, VideoCodec.H264, 2560, 1440)]
    [InlineData(5120, 1440, 0, VideoCodec.H264, 4096, 1152)]
    [InlineData(5120, 1440, 0, VideoCodec.Hevc, 5120, 1440)]
    [InlineData(1367, 769, 0, VideoCodec.H264, 1368, 768)]
    public void La_taille_de_sortie_respecte_les_limites(int w, int h, int max, VideoCodec codec, int ew, int eh) =>
        Assert.Equal((ew, eh), VideoFormat.OutputSize(w, h, max, codec));

    [Theory]
    [InlineData(1920, 1080)]
    [InlineData(1280, 1024)]
    [InlineData(1024, 768)]
    [InlineData(800, 1600)]
    [InlineData(3440, 1440)]
    public void L_image_tient_dans_la_sortie_sans_deformation(int w, int h)
    {
        var r = VideoFormat.Fit(w, h, 1920, 1080);
        Assert.True(r.X >= 0 && r.Y >= 0 && r.X + r.Width <= 1920 && r.Y + r.Height <= 1080);
        Assert.True(r.X % 2 == 0 && r.Y % 2 == 0 && r.Width % 2 == 0 && r.Height % 2 == 0);
        Assert.Equal((double)w / h, (double)r.Width / r.Height, 0.01);
    }

    [Fact]
    public void Le_debit_augmente_avec_la_qualite_et_la_taille()
    {
        long Rate(int w, int h, VideoQuality q) => VideoFormat.Bitrate(w, h, 60, q, VideoCodec.H264);
        Assert.True(Rate(1920, 1080, VideoQuality.Light) < Rate(1920, 1080, VideoQuality.Standard));
        Assert.True(Rate(1920, 1080, VideoQuality.Max) < Rate(2560, 1440, VideoQuality.Max));
        Assert.Equal(16_000_000, Rate(1920, 1080, VideoQuality.Standard));
    }

    [Fact]
    public void La_cadence_ne_derive_pas_et_saute_les_retards()
    {
        var pacer = new FramePacer(1000, 60);
        for (int i = 0; i < 60 * 3600; i++) Assert.Equal(i, pacer.Advance(pacer.NextDueTicks));
        Assert.Equal(1000 + 3600 * Clock.TicksPerSecond, pacer.NextDueTicks);
        Assert.Equal(0, pacer.Skipped);

        long late = pacer.NextDueTicks + Clock.Seconds(0.1);
        long index = pacer.Advance(late);
        Assert.Equal(60 * 3600 + 6, index);
        Assert.Equal(6, pacer.Skipped);
        Assert.Equal(index * 1500, pacer.PtsOf(index));
    }

    [Fact]
    public void Les_temps_media_sont_exacts()
    {
        Assert.Equal(90_000, MediaTime.FromTicks(Clock.TicksPerSecond));
        Assert.Equal(Clock.TicksPerSecond, MediaTime.ToTicks(90_000));
    }

    [Theory]
    [InlineData("Baldur's Gate 3", "Baldur's Gate 3")]
    [InlineData("PUBG: BATTLEGROUNDS", "PUBG BATTLEGROUNDS")]
    [InlineData("Tom Clancy's Rainbow Six® Siege", "Tom Clancy's Rainbow Six Siege")]
    [InlineData("  ..  ", "Jeu")]
    [InlineData("CON", "_CON")]
    [InlineData("a/b\\c", "a b c")]
    public void Les_noms_sont_valides_sous_Windows(string name, string expected) => Assert.Equal(expected, ClipNaming.Sanitize(name));

    [Fact]
    public void Un_fichier_existant_n_est_jamais_ecrase()
    {
        using var folder = new TempFolder();
        var time = new DateTime(2026, 12, 31, 23, 59, 58);
        string first = ClipNaming.BuildPath(folder.Path, "Jeu", time, CaptureKind.Clip);
        Directory.CreateDirectory(Path.GetDirectoryName(first)!);
        File.WriteAllText(first, "");
        string second = ClipNaming.BuildPath(folder.Path, "Jeu", time, CaptureKind.Clip);
        Assert.NotEqual(first, second);
        Assert.EndsWith("2026-12-31 23-59-58 2.mp4", second);
    }

    [Fact]
    public void Chaque_texte_existe_dans_les_deux_langues()
    {
        var fr = Strings.For(UiLanguage.French, false);
        var en = Strings.For(UiLanguage.English, true);
        Assert.True(Strings.For(UiLanguage.Auto, true).IsFrench);
        var texts = typeof(Strings).GetProperties().Where(p => p.PropertyType == typeof(string)).ToList();
        Assert.NotEmpty(texts);
        foreach (var p in texts)
        {
            Assert.False(string.IsNullOrWhiteSpace((string)p.GetValue(fr)!), p.Name);
            Assert.False(string.IsNullOrWhiteSpace((string)p.GetValue(en)!), p.Name);
        }
    }
}

public class GameDetectorTests
{
    private sealed class Hints : IGameHints
    {
        public HashSet<string> Windows = [];
        public string? Product;
        public List<string> Manifests = [];
        public bool IsKnownToWindows(string exePath) => Windows.Contains(exePath);
        public string? ProductName(string exePath) => Product;
        public IEnumerable<string> ReadSteamManifests(string steamAppsFolder) => steamAppsFolder == @"D:\Steam\steamapps" ? Manifests : [];
    }

    private readonly Hints _hints = new();
    private readonly Settings _settings = new();

    private DetectedGame? Identify(string path, Settings? settings = null) => new GameDetector(_hints).Identify(path, settings ?? _settings);

    [Fact]
    public void Un_jeu_du_catalogue_est_reconnu() =>
        Assert.Equal("VALORANT", Identify(@"C:\Riot Games\VALORANT\live\ShooterGame\Binaries\Win64\VALORANT-Win64-Shipping.exe")!.Name);

    [Fact]
    public void Un_jeu_Steam_prend_son_nom_du_manifeste()
    {
        _hints.Manifests.Add("\"AppState\"\n{\n\t\"appid\"\t\t\"1086940\"\n\t\"name\"\t\t\"Baldur's Gate 3\"\n\t\"installdir\"\t\t\"Baldurs Gate 3\"\n}");
        var game = Identify(@"D:\Steam\steamapps\common\Baldurs Gate 3\bin\bg3.exe");
        Assert.Equal("Baldur's Gate 3", game!.Name);
        Assert.Equal(GameEvidence.Library, game.Evidence);
    }

    [Fact]
    public void Sans_manifeste_le_dossier_sert_de_nom() =>
        Assert.Equal("Hades", Identify(@"D:\Steam\steamapps\common\Hades\x64\Hades.exe")!.Name);

    [Theory]
    [InlineData(@"C:\Program Files (x86)\Steam\steam.exe")]
    [InlineData(@"D:\Steam\steamapps\common\wallpaper_engine\wallpaper64.exe")]
    [InlineData(@"C:\Riot Games\Riot Client\RiotClientServices.exe")]
    [InlineData(@"C:\Program Files\Google\Chrome\Application\chrome.exe")]
    [InlineData("")]
    public void Un_lanceur_ou_un_navigateur_n_est_pas_un_jeu(string path) => Assert.Null(Identify(path));

    [Fact]
    public void La_liste_de_Windows_complete_la_detection()
    {
        const string path = @"E:\Jeux\MonJeu\game.exe";
        Assert.Null(Identify(path));
        _hints.Windows.Add(path);
        _hints.Product = "Mon Jeu™";
        Assert.Equal("Mon Jeu", Identify(path)!.Name);
    }

    [Fact]
    public void Les_choix_de_l_utilisateur_priment()
    {
        var settings = _settings with
        {
            CustomGames = [new CustomGame { Exe = "emulateur.exe", Name = "Émulateur" }],
            IgnoredGames = ["cs2.exe"],
        };
        Assert.Equal("Émulateur", Identify(@"C:\Outils\Emulateur.exe", settings)!.Name);
        Assert.Null(Identify(@"D:\Steam\steamapps\common\cs2\cs2.exe", settings));
    }
}
