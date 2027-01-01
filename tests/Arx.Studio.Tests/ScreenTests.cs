using Arx.Core.Config;
using Arx.Core.Library;
using Arx.Core.Replay;
using Arx.Core.Shield;
using Arx.Core.Speech;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;

namespace Arx.Studio.Tests;

public class ScreenTests
{
    [Fact]
    public Task La_bibliotheque_montre_cherche_et_filtre() => Stage.Run(async () =>
    {
        var studio = Stage.NewStudio();
        var file = ClipFile.Scan(Stage.Clips)[0];
        studio.Library.Set(file.Key, new ClipNotes { Favorite = true, Title = "Le clutch à un contre quatre", Tags = ["clutch"] });
        var window = Stage.Open(studio);
        var page = Assert.IsType<LibraryPage>(window.Page);
        Assert.Equal(5, page.Count);
        await Stage.Until(() => Stage.All<TextBlock>(page).Count(t => t.Text == "0:12") == 1);
        await Stage.Until(() => Stage.All<TextBlock>(page).Any(t => t.Text == "0:05"));
        window.MouseMove(new Point(500, 260));
        await Stage.Picture(window, "bibliotheque");
        page.SearchFor("CLUTCH");
        await Stage.Settle(50);
        Assert.Single(Stage.All<StripView>(page));
        page.SearchFor("");
        Stage.Click(page, "Rocket League");
        await Stage.Settle(50);
        Assert.Equal(2, Stage.All<StripView>(page).Count());
        window.Close();
    });

    [Fact]
    public Task La_bibliotheque_se_parcourt_au_clavier() => Stage.Run(async () =>
    {
        var window = Stage.Open(Stage.NewStudio());
        await Stage.Settle();
        var page = (LibraryPage)window.Page!;
        string? Focused() => window.FocusManager?.GetFocusedElement() is Control c ? Avalonia.Automation.AutomationProperties.GetName(c) : null;
        var frames = Stage.All<Border>(page).Where(b => b.Focusable).ToList();
        Assert.True(frames.Count >= 4);
        frames[0].Focus(NavigationMethod.Tab);
        string first = Focused()!;
        Assert.StartsWith("Counter-Strike 2, Aujourd'hui", first);
        async Task Press(Key key)
        {
            window.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
            await Stage.Settle(120);
        }
        await Press(Key.Right);
        Assert.NotEqual(first, Focused());
        await Stage.Picture(window, "clavier");
        await Press(Key.Left);
        Assert.Equal(first, Focused());
        await Press(Key.Down);
        Assert.Contains("Hier", Focused());
        await Press(Key.Up);
        await Press(Key.Enter);
        await Stage.Until(() => window.Page is EditorPage);
        window.Close();
    });

    [Fact]
    public Task L_accueil_guide_le_premier_lancement() => Stage.Run(async () =>
    {
        var studio = Stage.NewStudio(clips: Path.Combine(Stage.Home, "neuf"), welcomed: false);
        var window = Stage.Open(studio);
        var page = Assert.IsType<WelcomePage>(window.Page);
        await Stage.Settle(900);
        await Stage.Picture(window, "accueil-1");
        Stage.Click(page, "1 min");
        Assert.Equal(60, studio.Current.BufferSeconds);
        Stage.Click(page, "Continuer");
        await Stage.Settle(900);
        await Stage.Picture(window, "accueil-2");
        ((ToggleSwitch)Stage.Named(page, "Discord sur sa propre piste")).IsChecked = false;
        Assert.False(studio.Current.ChatAudio);
        Stage.Click(page, "Retour");
        Assert.Equal(0, page.Step);
        Stage.Click(page, "Continuer");
        Stage.Click(page, "Continuer");
        await Stage.Settle(900);
        await Stage.Picture(window, "accueil-3");
        Assert.False(studio.Current.VoiceEnabled);
        Stage.Click(page, "C'est parti");
        Assert.True(studio.Current.Welcomed);
        Assert.IsType<LibraryPage>(window.Page);
        window.Close();

        // Une personne qui a déjà des clips n'est pas dérangée.
        var old = Stage.Open(Stage.NewStudio(welcomed: false));
        Assert.IsType<LibraryPage>(old.Page);
        old.Close();
    });

    [Fact]
    public Task Une_bibliotheque_vide_explique_quoi_faire() => Stage.Run(async () =>
    {
        var window = Stage.Open(Stage.NewStudio(french: false, clips: Path.Combine(Stage.Home, "vide")));
        await Stage.Picture(window, "vide");
        Assert.Contains(Stage.All<TextBlock>(window), t => t.Text == "No clips yet");
        window.Close();
    });

    [Fact]
    public Task Les_reglages_s_appliquent_aussitot() => Stage.Run(async () =>
    {
        var studio = Stage.NewStudio();
        var window = Stage.Open(studio);
        window.ShowSettings();
        await Stage.Picture(window, "reglages");
        var page = (Visual)window.Page!;
        Stage.Click(page, "5 min");
        Assert.Equal(300, studio.Current.BufferSeconds);
        Assert.Equal(1, ((PortableServices)studio.Services).Notifications);

        // Une autre touche est acceptée, une touche déjà prise est refusée.
        var key = Stage.Named(page, "F8");
        key.Focus();
        Stage.Click(page, "F8");
        window.KeyPress(Key.F6, RawInputModifiers.Control, PhysicalKey.F6, null);
        Assert.Equal("Ctrl+F6", studio.Current.ClipHotkey);
        key.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("Alt+F9", studio.Current.RecordingHotkey);
        window.KeyPress(Key.F9, RawInputModifiers.Alt, PhysicalKey.F9, null);
        Assert.Equal("Ctrl+F6", studio.Current.ClipHotkey);

        var scroll = Stage.All<ScrollViewer>(page).First();
        scroll.Offset = new Vector(0, 620);
        await Stage.Picture(window, "reglages-son");

        ((ToggleSwitch)Stage.Named(page, "Commande vocale")).IsChecked = true;
        Assert.True(studio.Current.VoiceEnabled);
        var phrases = Stage.All<TextBox>(page).First(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Tes phrases pour garder un clip");
        phrases.Focus();
        phrases.Text = "Arx, garde ça !, belle xyz";
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Assert.Equal(["garde ça", "belle xyz"], studio.Current.VoicePhrases);
        await Stage.Until(() => Stage.All<TextBlock>(window).Any(t => t.Text?.Contains("Mot inconnu du moteur vocal : xyz") == true));
        phrases.BringIntoView(new Rect(0, 0, 10, 330));
        await Stage.Picture(window, "reglages-voix");

        // Le sommaire mène à chaque section. Un jeu ajouté se retire.
        ((SettingsPage)window.Page!).AddGame("MonJeu.exe");
        window.ShowSettings();
        page = (Visual)window.Page!;
        await Stage.Settle();
        Stage.Click(page, "Jeux");
        await Stage.Picture(window, "reglages-jeux");
        Assert.Contains(Stage.All<TextBlock>(page), t => t.Text == "MonJeu.exe · ajouté par toi");
        Stage.Click(page, "Retirer");
        Assert.Empty(studio.Current.CustomGames);
        Stage.Click(page, "Aide");
        Stage.Click(page, "Exporter les journaux");
        await Stage.Picture(window, "reglages-aide");
        Assert.Contains(Stage.All<TextBlock>(window), t => t.Text?.StartsWith("ARX REWIND ne tourne pas") == true);
        window.Close();
    });

    [Fact]
    public Task L_editeur_coupe_et_exporte_sans_perte() => Stage.Run(async () =>
    {
        var studio = Stage.NewStudio();
        var window = Stage.Open(studio);
        var clip = ClipFile.Scan(Stage.Clips)[0];
        var marks = new MarkStore(AppPaths.Marks);
        marks.Add(clip.Date.AddSeconds(6), clip.Game);
        Assert.Equal(1, marks.Attach(clip.Key, clip.Game, clip.Date, 12));
        window.OpenEditor(clip);
        await Stage.Until(() => window.Page is EditorPage);
        var page = (EditorPage)window.Page!;
        await Stage.Until(() => Stage.All<Image>(page).First().Source is not null);
        page.Trim(2, 9);
        page.SeekTo(3.2);
        await Stage.Settle(1200);
        await Stage.Picture(window, "editeur");
        Assert.True(page.Project.CanCopy);
        Assert.Equal(7, page.Project.Seconds, 3);

        Stage.Click(page, "Exporter");
        string game = Path.GetDirectoryName(ClipFile.Scan(Stage.Clips)[0].Path)!;
        await Stage.Until(() => Directory.EnumerateFiles(game, "*(montage)*.mp4").Any());
        await Stage.Settle(600);
        string edited = Directory.EnumerateFiles(game, "*(montage)*.mp4").Single();
        var media = await Stage.Tool.ProbeAsync(edited);
        File.Delete(edited);
        Assert.InRange(media.Seconds, 6.9, 7.2);
        window.Close();
    });

    [Fact]
    public Task L_editeur_assemble_recadre_et_ecrit() => Stage.Run(async () =>
    {
        var studio = Stage.NewStudio();
        var window = Stage.Open(studio);
        var files = ClipFile.Scan(Stage.Clips);
        window.OpenEditor(files.First(f => f.Game == "Rocket League"));
        await Stage.Until(() => window.Page is EditorPage);
        var page = (EditorPage)window.Page!;
        page.Append(files.First(f => f.Game == "Minecraft"));
        await Stage.Until(() => page.Project.Parts.Count == 2);
        page.SeekTo(3);
        page.Split();
        Assert.Equal(3, page.Project.Parts.Count);
        Stage.Click(page, "×½");
        Stage.Click(page, "9:16");
        Stage.Click(page, "Fond flou");
        Stage.All<TextBox>(page).First().Text = "But de la dernière seconde";
        await Stage.Settle(1500);
        await Stage.Picture(window, "montage");
        Assert.False(page.Project.CanCopy);
        Assert.Single(page.Project.Overlays);
        Assert.Equal((608, 1080).Item1 * 1.0 / 1080, page.Project.OutputSize.Width * 1.0 / page.Project.OutputSize.Height, 2);
        window.Close();
    });

    /// <summary>« Entend » toujours la même scène dans Counter-Strike, rien ailleurs.</summary>
    private sealed class FixedSpeech(List<string> read, Func<Task> wait) : ISpeechEngine
    {
        public async Task<SpeechAnswer> ReadAsync(string path, CancellationToken cancel)
        {
            await wait().WaitAsync(cancel);
            read.Add(Path.GetFileName(path));
            if (!path.Contains("Counter-Strike 2 ")) return path.Contains("Minecraft") ? new SpeechAnswer { Error = "illisible" } : new SpeechAnswer { Words = [] };
            static IEnumerable<SpokenWord> Say(string text, double at, AudioRole role) => text.Split(' ').Select((w, i) => new SpokenWord(w, at + i * 0.3, at + i * 0.3 + 0.28, role));
            return new SpeechAnswer { Words = [.. Say("Attends il y en a un derrière toi.", 1, AudioRole.Microphone), .. Say("Oh mais quel clutch, t'es un monstre !", 4, AudioRole.Microphone), .. Say("On a gagné les gars !", 5.5, AudioRole.Chat)] };
        }

        public void Dispose() { }
    }

    [Fact]
    public Task Les_paroles_se_cherchent_et_deviennent_des_sous_titres() => Stage.Run(async () =>
    {
        var studio = Stage.NewStudio();
        var services = (PortableServices)studio.Services;
        var read = new List<string>();
        var gate = new TaskCompletionSource();
        services.Speech = () => new FixedSpeech(read, () => gate.Task);
        services.GameRunning = true;
        var window = Stage.Open(studio);
        var library = (LibraryPage)window.Page!;
        int clips = ClipFile.Scan(Stage.Clips).Count;

        // Un jeu tourne : rien ne démarre. Une partie lancée pendant l'écoute l'arrête aussitôt.
        await Stage.Until(() => studio.Speech.State == SpeechState.Waiting);
        services.GameRunning = false;
        await Stage.Until(() => studio.Speech.State == SpeechState.Working);
        await Stage.Settle(200);
        services.GameRunning = true;
        await Stage.Until(() => studio.Speech.State == SpeechState.Waiting);
        Assert.Empty(read);
        Assert.Equal(clips, studio.Speech.Pending);
        services.GameRunning = false;
        gate.SetResult();
        await Stage.Until(() => studio.Speech.State == SpeechState.Idle);
        Assert.Equal(clips, read.Count);

        library.SearchFor("quel clutch");
        await Stage.Settle(600);
        await Stage.Picture(window, "paroles-recherche");
        Assert.Contains(Stage.All<TextBlock>(window), t => t.Text == "0:04");
        library.Open(ClipFile.Scan(Stage.Clips).First(f => f.Game == "Counter-Strike 2"));
        await Stage.Until(() => window.Page is EditorPage);
        var page = (EditorPage)window.Page!;
        await Stage.Until(() => Stage.All<Image>(page).First().Source is not null);
        Assert.InRange(page.Player.Position, 3.5, 3.8);

        Assert.True(page.Project.CanCopy);
        Stage.Click(page, "Tous");
        Assert.True(page.Project.HasSubtitles);
        page.SeekTo(5.75);
        await Stage.Settle(1500);
        await Stage.Picture(window, "sous-titres");
        Stage.Click(page, "Toi");
        Assert.All(page.Project.Parts[0].Words, w => Assert.Equal(AudioRole.Microphone, w.Role));
        Stage.Click(page, "Corriger le texte");
        await Stage.Picture(window, "paroles-correction");
        Stage.All<TextBox>(window).First(t => t.Text == "Oh mais quel clutch, t'es un monstre !").Text = "Oh mais quel ace, t'es un monstre !";
        Stage.Click(window, "Enregistrer");
        Assert.Contains(page.Project.Parts[0].Words, w => w.Text == "ace,");
        Stage.Click(page, "Aucun");
        Assert.True(page.Project.CanCopy);

        window.ShowSettings("Paroles");
        await Stage.Settle(600);
        await Stage.Picture(window, "reglages-paroles");
        window.Close();
        studio.Speech.Transcripts.Clear();

        // Sans le modèle, rien n'est promis : un bouton pour l'installer.
        var bare = Stage.Open(Stage.NewStudio());
        bare.ShowSettings("Paroles");
        await Stage.Settle(600);
        await Stage.Picture(bare, "reglages-paroles-absent");
        Assert.Contains(Stage.All<TextBlock>(bare), t => t.Text == "Télécharger");
        bare.Close();
    });

    /// <summary>Lit toujours la même adresse au même endroit, et une notification pendant quelques images.</summary>
    private sealed class FixedReader : ITextReader
    {
        private int _count;

        public Task<IReadOnlyList<TextLine>> ReadAsync(byte[] bgra, int width, int height)
        {
            _count++;
            List<TextLine> lines = [new([new TextWord("adam.test@example.com", new Box(0.1, 0.2, 0.22, 0.03))])];
            if (_count is > 3 and < 8) lines.Add(new([new TextWord("Discord", new Box(0.8, 0.8, 0.05, 0.02))]));
            return Task.FromResult<IReadOnlyList<TextLine>>(lines);
        }

        public void Dispose() { }
    }

    [Fact]
    public Task Le_bouclier_propose_et_attend_une_reponse_avant_l_export() => Stage.Run(async () =>
    {
        var studio = Stage.NewStudio();
        var services = (PortableServices)studio.Services;
        var window = Stage.Open(studio);
        window.OpenEditor(ClipFile.Scan(Stage.Clips).First(f => f.Game == "Counter-Strike 2"));
        await Stage.Until(() => window.Page is EditorPage);
        var page = (EditorPage)window.Page!;
        await Stage.Until(() => Stage.All<Image>(page).First().Source is not null);

        // Ni pendant une partie, ni sans lecture de texte.
        services.Reader = new FixedReader();
        services.GameRunning = true;
        Stage.Click(page, "Chercher dans l'image");
        await Stage.Settle();
        Assert.Empty(page.Zones);
        services.GameRunning = false;
        Stage.Click(page, "Chercher dans l'image");
        await Stage.Until(() => page.Zones.Count == 2);
        await Stage.Settle(1000);
        await Stage.Picture(window, "bouclier");
        Assert.All(page.Zones, z => Assert.Null(z.Blur));
        Assert.True(page.Project.CanCopy);

        // L'export s'arrête tant que rien n'est tranché.
        Stage.Click(page, "Exporter");
        await Stage.Picture(window, "bouclier-question");
        Stage.Click(window, "Annuler");
        string folder = Path.Combine(Stage.Clips, "Counter-Strike 2");
        Assert.Empty(Directory.EnumerateFiles(folder, "*(montage)*.mp4"));
        Stage.Click(page, "Tout flouter");
        Assert.All(page.Zones, z => Assert.True(z.Blur));
        Assert.Equal(2, page.Project.Parts[0].Masks.Count);
        Assert.False(page.Project.CanCopy);
        await Stage.Settle(1000);
        await Stage.Picture(window, "bouclier-floute");

        // Une nouvelle recherche garde les réponses déjà données.
        services.Reader = new FixedReader();
        var before = page.Zones[0];
        Stage.Click(page, "Chercher dans l'image");
        await Stage.Until(() => page.Zones.Count == 2 && page.Zones[0] != before);
        Assert.All(page.Zones, z => Assert.True(z.Blur));

        // Chaque zone reste modifiable une par une.
        Stage.Click(page, "Laisser");
        Assert.Single(page.Project.Parts[0].Masks);
        window.Close();
    });

    [Fact]
    public Task La_lecture_avance_a_la_bonne_vitesse() => Stage.Run(async () =>
    {
        var studio = Stage.NewStudio();
        var window = Stage.Open(studio);
        window.OpenEditor(ClipFile.Scan(Stage.Clips)[0]);
        await Stage.Until(() => window.Page is EditorPage);
        var page = (EditorPage)window.Page!;
        page.TogglePlay();
        await Stage.Until(() => page.Player.Position > 0.3);
        double from = page.Player.Position;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await Stage.Until(() => clock.Elapsed.TotalSeconds >= 2);
        double advanced = page.Player.Position - from;
        Assert.InRange(advanced, 1.6, 2.4);
        page.TogglePlay();
        Assert.False(page.Player.IsPlaying);
        window.Close();
    });
}
