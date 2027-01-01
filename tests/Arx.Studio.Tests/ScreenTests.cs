using Arx.Core.Editing;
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

    /// <summary>La même action filmée par deux joueurs : chacun sa voix dans son micro, l'autre en retard dans Discord.</summary>
    private static (string Mine, string Friend) TwoViews(string folder)
    {
        string voices = Path.Combine(Stage.Root, "tests", "donnees", "voix");
        string Clip(string target, double start, double length, int mic, int chat, string back, string beam, string player)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            string cut = $"atrim={FFmpegTool.Number(start)}:{FFmpegTool.Number(start + length)},asetpts=PTS-STARTPTS,aformat=sample_rates=48000:channel_layouts=stereo,asplit";
            string Voice(int input, int delay) => $"[{input}]aresample=48000,adelay={(input == 2 ? 6000 : 10000) + delay}[c{input}];[{input + 2}]aresample=48000,adelay={(input == 2 ? 15000 : 19000) + delay}[d{input}];[c{input}][d{input}]amix=2:normalize=0,apad=whole_dur=30,{cut}";
            Stage.Tool.RunAsync("ffmpeg", ["-v", "error", "-y", "-f", "lavfi", "-i", $"gradients=s=1280x720:c0={back}:c1={beam}:c2={back}:n=3:speed=0.01:r=20:d=30", "-f", "lavfi", "-i", $"anoisesrc=color=pink:a=0.04:r=48000:d=30:seed={mic}",
                "-i", Path.Combine(voices, "parole-toi.wav"), "-i", Path.Combine(voices, "parole-discord.wav"), "-i", Path.Combine(voices, "fr-deux-minutes.wav"), "-i", Path.Combine(voices, "fr-supprime.wav"),
                "-filter_complex", $"[0]trim={FFmpegTool.Number(start)}:{FFmpegTool.Number(start + length)},setpts=PTS-STARTPTS[v];{Voice(mic, 0)}[m][m2];{Voice(chat, 160)}[h][h2];[1]{cut}[g][g2];[m2][h2][g2]amix=3:normalize=0[x]",
                "-map", "[v]", "-map", "[x]", "-map", "[g]", "-map", "[m]", "-map", "[h]", "-c:v", "libopenh264", "-b:v", "3M", "-g", "30", "-c:a", "aac",
                "-metadata:s:a:0", "handler_name=arx-mix", "-metadata:s:a:1", "handler_name=arx-game", "-metadata:s:a:2", "handler_name=arx-microphone", "-metadata:s:a:3", "handler_name=arx-chat",
                "-metadata", $"comment={{\"arx\":1,\"startUtc\":\"{new DateTime(2027, 1, 1, 20, 0, 0, DateTimeKind.Utc).AddSeconds(start):O}\"{player}}}", target]).GetAwaiter().GetResult();
            return target;
        }
        return (Clip(Path.Combine(folder, "clips", "Rocket League", "Rocket League 2027-01-01 21-00-25.mp4"), 2, 24, 2, 3, "0x13263c", "0x4a8fc9", ""),
            Clip(Path.Combine(folder, "recu", "vue de Nina.mp4"), 4.5, 23, 3, 2, "0x3a1c14", "0xd08a5a", ",\"player\":\"Nina\""));
    }

    [Fact]
    public Task La_vue_d_un_ami_se_cale_et_se_monte() => Stage.Run(async () =>
    {
        string folder = Directory.CreateTempSubdirectory("arx-vues-").FullName;
        var (mine, friend) = await Task.Run(() => TwoViews(folder));
        var studio = Stage.NewStudio(clips: Path.Combine(folder, "clips"));
        var window = Stage.Open(studio);
        window.OpenEditor(ClipFile.FromPath(mine)!);
        await Stage.Until(() => window.Page is EditorPage);
        var page = (EditorPage)window.Page!;
        await Stage.Until(() => Stage.All<Image>(page).First().Source is not null);

        // Un jeu tourne : le calage attend.
        ((PortableServices)studio.Services).GameRunning = true;
        await page.AddFriendAsync(friend);
        Assert.Empty(page.Project.Parts[0].Angles);
        ((PortableServices)studio.Services).GameRunning = false;
        await page.AddFriendAsync(friend);
        var angle = Assert.Single(page.Project.Parts[0].Angles);
        Assert.InRange(angle.Offset, -2.53, -2.47);
        Assert.Equal(ViewLayout.Split, page.Project.Parts[0].View.Layout);
        page.SeekTo(9);
        await Stage.Settle(1500);
        await Stage.Picture(window, "pov-partage");
        Assert.Equal("Calé au son", Stage.All<TextBlock>(page).Select(t => t.Text).FirstOrDefault(t => t?.StartsWith("Calé") == true));

        // Une zone tracée sur la moitié droite appartient à la vue de Nina.
        page.AddZone(new Box(0.6, 0.2, 0.1, 0.1));
        Assert.Empty(page.Project.Parts[0].Masks);
        var mask = Assert.Single(page.Project.Parts[0].Angles[0].Masks);
        Assert.InRange(mask.Box.X, 0.34, 0.36);
        Assert.InRange(mask.Box.Width, 0.099, 0.101);

        Stage.Click(page, "Incrusté");
        await Stage.Settle(1500);
        await Stage.Picture(window, "pov-incruste");
        Stage.Click(page, "Plus tôt");
        Assert.Equal(angle.Offset + 0.05, page.Project.Parts[0].Angles[0].Offset, 6);
        await Stage.Settle(300);
        Assert.Contains(Stage.All<TextBlock>(page), t => t.Text == "Calé à la main");

        page.AutoCamera();
        await Stage.Until(() => page.Project.Parts.Count > 1);
        Assert.Contains(page.Project.Parts, p => p.Visible is [1]);
        Assert.Contains(page.Project.Parts, p => p.Visible is [0]);
        Assert.Equal(24, page.Project.Seconds, 1);
        await Stage.Settle(1500);
        await Stage.Picture(window, "pov-cameras");
        int shots = page.Project.Parts.Count;
        page.AutoCamera();
        await Stage.Settle(1500);
        Assert.Equal(shots, page.Project.Parts.Count);

        Stage.Click(page, "Retirer");
        Assert.All(page.Project.Parts, p => Assert.Equal([0], p.Visible));
        window.Close();
        Directory.Delete(folder, true);
    });

    [Fact]
    public Task Les_freezes_se_voient_sur_la_timeline() => Stage.Run(async () =>
    {
        // Une partie à 144 images par seconde, un peu irrégulière, avec deux arrêts.
        var file = ClipFile.Scan(Stage.Clips)[0];
        var random = new Random(5);
        var frames = new List<Arx.Core.Frames.Frame>();
        bool first = false, second = false;
        for (double t = 0; t < 12;)
        {
            double ms = 6.9 + random.NextDouble() * 1.4 + (t is > 8 and < 9.5 ? 5 : 0);
            if (t > 3.2 && !first) (ms, first) = (420, true);
            if (t > 6.5 && !second) (ms, second) = (95, true);
            t += ms / 1000;
            frames.Add(new(Arx.Core.Util.Clock.Seconds(t), (float)ms, 1));
        }
        var store = new Arx.Core.Frames.FrameStore(AppPaths.Frames);
        store.Save(file.Key, Arx.Core.Frames.FrameTrack.From(frames, 0, 12));
        try
        {
            var studio = Stage.NewStudio();
            var window = Stage.Open(studio);
            window.OpenEditor(file);
            await Stage.Until(() => window.Page is EditorPage);
            var page = (EditorPage)window.Page!;
            await Stage.Until(() => Stage.All<Image>(page).First().Source is not null);
            await Stage.Settle(900);
            Assert.Contains(Stage.All<TextBlock>(page), t => t.Text == "2 freezes");
            Stage.All<Button>(page).First(b => b.Content is TextBlock { Text: { } text } && text.Contains("420 ms")).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Stage.Settle(700);
            Assert.InRange(page.At, 2.6, 2.8);
            page.SeekTo(3.4);
            await Stage.Settle(700);
            await Stage.Picture(window, "fluidite");

            // Sans mesure, ni graphe ni section.
            store.Forget(file.Key);
            window.ShowLibrary();
            await Stage.Settle(300);
            window.OpenEditor(file);
            await Stage.Until(() => window.Page is EditorPage);
            await Stage.Settle(300);
            Assert.DoesNotContain(Stage.All<TextBlock>(window), t => t.IsEffectivelyVisible && t.Text == "Fluidité");

            studio.Change(s => s with { MeasureFrames = true });
            window.ShowSettings();
            await Stage.Settle(300);
            ((SettingsPage)window.Page!).GoTo("Fluidité");
            await Stage.Settle(500);
            await Stage.Picture(window, "fluidite-reglages");
            Stage.Click(window, "Autoriser");
            await Stage.Settle(300);
            Assert.True(studio.Current.FramesAllowed);
            Assert.Contains(Stage.All<TextBlock>(window), t => t.Text?.StartsWith("C'est autorisé") == true);
            window.Close();
        }
        finally { store.Forget(file.Key); }
    });

    [Fact]
    public Task Un_best_of_est_propose_puis_se_modifie() => Stage.Run(async () =>
    {
        string music = Path.Combine(Directory.CreateTempSubdirectory("arx-musique-").FullName, "Nuit blanche.m4a");
        // 120 temps par minute, le premier à 0,3 s, un sur quatre plus fort.
        await Stage.Tool.RunAsync("ffmpeg", ["-v", "error", "-y", "-f", "lavfi", "-i",
            "aevalsrc='if(gte(t,0.3),(0.35+0.35*lt(mod(t-0.3,2),0.5))*sin(2*PI*60*mod(t-0.3,0.5))*exp(-12*mod(t-0.3,0.5))+0.1*(random(0)-0.5)*exp(-60*mod(t-0.3,0.25)),0)':s=48000:d=70", "-c:a", "aac", music]);
        var studio = Stage.NewStudio();
        var window = Stage.Open(studio);
        await Stage.Settle(600);
        await Stage.Picture(window, "bestof-proposition");
        Assert.Contains(Stage.All<TextBlock>(window), t => t.Text?.StartsWith("3 clips pendant") == true);
        Stage.Click(window, "Préparer");
        await Stage.Settle(400);
        await Stage.Picture(window, "bestof-choix");
        window.CloseSheet();

        var session = Arx.Core.BestOf.Session.Last(ClipFile.Scan(Stage.Clips))!;
        Assert.Equal(3, session.Clips.Count);
        ((PortableServices)studio.Services).GameRunning = true;
        await BestOfSheet.MakeAsync(window, session, music, 20);
        Assert.IsType<LibraryPage>(window.Page);
        ((PortableServices)studio.Services).GameRunning = false;
        await BestOfSheet.MakeAsync(window, session, music, 20);
        await Stage.Until(() => window.Page is EditorPage);
        var page = (EditorPage)window.Page!;
        await Stage.Until(() => Stage.All<Image>(page).First().Source is not null);
        await Stage.Settle(1200);
        await Stage.Picture(window, "bestof-montage");
        var made = page.Project;
        Assert.Equal(3, made.Parts.Count);
        double Off(double time) => Math.Abs((time - 0.3) / 0.5 - Math.Round((time - 0.3) / 0.5)) * 0.5;
        double at = made.Music!.Start;
        foreach (var part in made.Parts) { Assert.InRange(Off(at), 0, 0.03); at += part.Seconds; }

        // Modifié à la main, le montage se recale d'un clic.
        page.Trim(made.Parts[0].In, made.Parts[0].Out - 0.3);
        Assert.True(Off(made.Music.Start + page.Project.Parts[0].Seconds) > 0.1);
        page.SnapCuts();
        Assert.InRange(Off(made.Music.Start + page.Project.Parts[0].Seconds), 0, 0.03);

        // Déjà proposé : on ne redemande pas.
        window.ShowLibrary();
        await Stage.Settle(400);
        Assert.DoesNotContain(Stage.All<TextBlock>(window), t => t.IsEffectivelyVisible && t.Text?.StartsWith("3 clips pendant") == true);
        window.Close();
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
