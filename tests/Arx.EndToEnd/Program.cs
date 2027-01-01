using System.Diagnostics;
using System.Globalization;
using System.Text;
using Arx.Core.Config;
using Arx.Core.Frames;
using Arx.Core.Library;
using Arx.Core.Replay;
using Arx.Core.Speech;
using Arx.Core.Util;
using Arx.Windows.Diagnostics;
using Arx.Media;
using Arx.Windows.Shell;
using TerraFX.Interop.Windows;
using Win32 = TerraFX.Interop.Windows.Windows;

// Scénario complet, avec l'application publiée : lancer le jeu, appuyer sur F8, relire les clips.
// Usage : ArxBoutEnBout <dossier de l'app> <faux jeu.exe> <dossier de ffmpeg> <dossier de sortie> <dossier des phrases>
Console.OutputEncoding = Encoding.UTF8;
var test = new Scenario(args[0], args[1], args[2], args[3], args[4]);
return test.Run();

internal sealed unsafe class Scenario(string appFolder, string gameExe, string ffmpegFolder, string output, string phrases)
{
    private const int BufferSeconds = 15;
    private const int F8 = 0x77, F9 = 0x78, F10 = 0x79, Shift = 0x10, Alt = 0x12;
    private static readonly string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ArxRewind");
    private readonly string _clips = Path.Combine(output, "clips");
    private readonly List<string> _failures = [];

    private string Agent => Path.Combine(appFolder, "ArxRewind.exe");

    public int Run()
    {
        Win32.timeBeginPeriod(1);
        Directory.CreateDirectory(output);
        FirstPass();
        MonitorPass();
        VoicePass();
        InterfacePass();
        FramesPass();
        SpeechPass();
        Console.WriteLine();
        Console.WriteLine(_failures.Count == 0 ? "SCÉNARIO RÉUSSI" : $"{_failures.Count} ÉCHEC(S) :\n  - " + string.Join("\n  - ", _failures));
        return _failures.Count == 0 ? 0 : 1;
    }

    /// <summary>Usage courant : fenêtre du jeu, tampon sur disque.</summary>
    private void FirstPass()
    {
        if (Directory.Exists(Data)) throw new InvalidOperationException($"{Data} existe déjà : ce test ne tourne que sur une machine neuve.");
        new SettingsStore(Path.Combine(Data, "reglages.json")).Update(s => s with
        {
            BufferSeconds = BufferSeconds, ClipsFolder = _clips, StartWithWindows = false, AutoUpdate = false,
            CustomGames = [new CustomGame { Exe = Path.GetFileName(gameExe), Name = "Faux jeu" }],
        });

        using var agent = Process.Start(new ProcessStartInfo(Agent, "--demarrage") { UseShellExecute = false })!;
        Process? game = null;
        try
        {
            Thread.Sleep(3000);
            Check("L'agent reste ouvert", !agent.HasExited);
            Press(F8);
            Thread.Sleep(1000);
            Check("F8 sans jeu ne crée aucun fichier", Files().Length == 0);

            game = Process.Start(new ProcessStartInfo(gameExe, "--son") { UseShellExecute = false })!;
            // Même programme, sans fenêtre, sous le nom de Discord.
            string discordExe = Path.Combine(Path.GetDirectoryName(gameExe)!, "Discord.exe");
            File.Copy(gameExe, discordExe, overwrite: true);
            _discord = Process.Start(new ProcessStartInfo(discordExe, "--discord") { UseShellExecute = false })!;
            WaitForLog("Encodeur retenu", 20);
            Console.WriteLine($"Premier plan : {ForegroundTitle()}");
            Thread.Sleep((BufferSeconds + 4) * 1000);

            SingleClip("F8", F8);
            Sound(Files().OrderBy(File.GetCreationTimeUtc).Last());
            SingleClip("Maj+F8, comme en courant", F8, Shift);
            Burst();
            Recording();
            Screenshot();
            Check("Mesure des FPS éteinte : PresentMon ne tourne pas", Process.GetProcessesByName("PresentMon").Length == 0);
            Check("Voix éteinte : ArxVoix ne tourne pas", Process.GetProcessesByName("ArxVoix").Length == 0);
            Measure();
            Resize(game);
            AfterGameClosed(game);
        }
        finally
        {
            if (game is { HasExited: false }) game.Kill();
            game?.Dispose();
            _discord?.Kill();
            Quit(agent);
        }
        string log = ReadLog();
        Check("Aucune erreur dans le journal", !log.Contains(" ERREUR "));
        Check("Aucun segment oublié sur le disque", Directory.GetFiles(Path.Combine(Data, "tampon")).Length == 0);
    }

    private void Quit(Process agent)
    {
        using var quit = Process.Start(new ProcessStartInfo(Agent, "--quitter") { UseShellExecute = false })!;
        quit.WaitForExit(10_000);
        Check("L'agent se ferme proprement", agent.WaitForExit(30_000) && agent.ExitCode == 0);
        if (!agent.HasExited) agent.Kill();
        CopyLogs();
    }

    /// <summary>Voie de secours des jeux en plein écran exclusif : écran entier, ici avec le tampon en mémoire.</summary>
    private void MonitorPass()
    {
        Console.WriteLine();
        Console.WriteLine("Seconde passe : écran entier, tampon en mémoire");
        new SettingsStore(Path.Combine(Data, "reglages.json")).Update(s => s with { Target = CaptureTarget.Monitor, BufferMode = BufferMode.Memory });
        using var agent = Process.Start(new ProcessStartInfo(Agent, "--demarrage") { UseShellExecute = false })!;
        using var game = Process.Start(new ProcessStartInfo(gameExe) { UseShellExecute = false })!;
        try
        {
            WaitForLog("15 s sur mémoire vive", 20);
            Thread.Sleep(10_000);
            var before = Files();
            Press(F8);
            string[] created = WaitForFiles(before, 1, 15);
            Check("Écran entier : un clip", created.Length == 1);
            if (created.Length == 0) return;
            string[] facts = Tool("ffprobe", "-v", "error", "-show_entries", "stream=width,height:format=duration", "-of", "csv=p=0", created[0])
                .Split([',', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries);
            Check($"Écran entier : taille de l'écran ({string.Join(" ", facts)})", facts is ["1024", "768", _]);
            Check("Écran entier : durée plausible", facts.Length == 3 && double.Parse(facts[2], CultureInfo.InvariantCulture) is > 5 and < 17.7);
        }
        finally
        {
            game.Kill();
            Quit(agent);
        }
        Check("Aucune erreur dans le journal après les deux passes", !ReadLog().Contains(" ERREUR "));
        var received = System.Text.RegularExpressions.Regex.Matches(ReadLog(), @"(Jeu|Discord) : (\d+)[.,]\d % du son reçu").Select(m => int.Parse(m.Groups[2].Value)).ToList();
        Check($"Le son arrive en entier ({string.Join(", ", received.Select(r => $"{r} %"))})", received.Count > 0 && received.All(r => r >= 97));
    }

    /// <summary>
    /// La commande vocale, avec des phrases de synthèse à la place du micro : cette machine n'en a pas.
    /// Le reste est réel : moteur, messages vers l'agent, clips, repères, corbeille.
    /// </summary>
    private void VoicePass()
    {
        Console.WriteLine();
        Console.WriteLine("Passe voix : français puis anglais");
        var settings = new SettingsStore(Path.Combine(Data, "reglages.json"));
        settings.Update(s => s with { Target = CaptureTarget.Auto, BufferMode = BufferMode.Disk, VoiceEnabled = true, VoiceLanguage = UiLanguage.French, VoicePhrases = ["garde ça"] });
        using var agent = Process.Start(new ProcessStartInfo(Agent, "--demarrage") { UseShellExecute = false })!;
        Process? game = null;
        try
        {
            Thread.Sleep(3000);
            Check("Voix : pas d'écoute sans jeu", Listeners().Length == 0);
            game = Process.Start(new ProcessStartInfo(gameExe) { UseShellExecute = false })!;
            WaitForLog("300 s sur", 20);
            Check("Voix : l'écoute démarre avec le jeu", Until(15, () => Listeners().Length == 1));
            Thread.Sleep((BufferSeconds + 9) * 1000);
            if (Listeners() is [int listener])
            {
                using var meter = new ProcessMeter((uint)listener, withGpu: false);
                var use = meter.Read();
                Console.WriteLine($"      ArxVoix : {use.PrivateWorkingSetMb:0} Mo de RAM privée, {use.WorkingSetMb:0} Mo au total");
                Process.GetProcessById(listener).Kill();
                Check("Voix : relancée après une panne", Until(40, () => Listeners() is [int other] && other != listener));
            }

            Spoken("fr-marque", 0);
            Thread.Sleep(2000);
            Check("« Arx, marque » pose un repère", File.Exists(AppPaths.Marks));
            if (Spoken("fr-clip", 1) is [string clip])
            {
                var times = ReadTimes(clip);
                double seconds = times.Count == 0 ? 0 : (times[^1] - times[0]) / 1000.0;
                Check($"« Arx, clip ça » : durée des réglages ({seconds:0.0} s)", seconds is >= BufferSeconds - 0.3 and <= BufferSeconds + 2.6);
                string line = ReadLog().Split('\n').Last(l => l.Contains("compris"));
                var heard = System.Text.RegularExpressions.Regex.Match(line, @"compris (\d+) ms");
                long ago = times.Count == 0 ? 0 : _spokenAt - times[^1];
                Check($"« Arx, clip ça » : s'arrête avant la phrase (reconnue {heard.Groups[1].Value} ms après son début, dernière image {ago} ms avant la fin du programme)", ago > 600 && ago < 8000);
                var file = Arx.Core.Library.ClipFile.FromPath(clip);
                double[] marks = file is null ? [] : new Arx.Core.Library.MarkStore(AppPaths.Marks).For(file.Key);
                Check($"Le repère est dans le clip (à {string.Join(", ", marks.Select(m => m.ToString("0.0", CultureInfo.InvariantCulture)))} s)", marks.Length == 1);
            }
            if (Spoken("fr-deux-minutes", 1) is [string longer])
            {
                var times = ReadTimes(longer);
                double seconds = times.Count == 0 ? 0 : (times[^1] - times[0]) / 1000.0;
                Check($"« les deux dernières minutes » : plus long que la touche ({seconds:0.0} s)", seconds > BufferSeconds + 5);
            }
            Spoken("fr-garde", 1);
            Spoken("fr-piege", 0, understood: false);

            string[] all = Files();
            Spoken("fr-oui", 0);
            Check("« Arx, oui » seul ne supprime rien", Files().SequenceEqual(all));
            Spoken("fr-supprime", 0);
            Spoken("fr-non", 0);
            Check("« Arx, non » garde le clip", Files().SequenceEqual(all));
            Spoken("fr-supprime", 0);
            Spoken("fr-oui", 0);
            Check("« Arx, supprime le dernier » puis « oui » : un clip en moins", Until(5, () => Files().Length == all.Length - 1));

            int before = Listeners().FirstOrDefault();
            settings.Update(s => s with { VoiceLanguage = UiLanguage.English });
            AgentWindow.Send(AgentCommand.Reload);
            Check("Voix : le changement de langue relance l'écoute", Until(15, () => Listeners() is [int other] && other != before));
            Spoken("en-clip", 1);
            Spoken("en-piege", 0, understood: false);

            settings.Update(s => s with { VoiceEnabled = false });
            AgentWindow.Send(AgentCommand.Reload);
            Check("Voix : l'éteindre ferme ArxVoix", Until(5, () => Listeners().Length == 0));
            settings.Update(s => s with { VoiceEnabled = true });
            AgentWindow.Send(AgentCommand.Reload);
            Check("Voix : la rallumer le relance", Until(15, () => Listeners().Length == 1));
            game.Kill();
            Check("Voix : la fin du jeu arrête l'écoute", Until(40, () => Listeners().Length == 0));
        }
        finally
        {
            if (game is { HasExited: false }) game.Kill();
            game?.Dispose();
            Quit(agent);
        }
        Check("Voix : rien ne reste après l'agent", Listeners().Length == 0);
        var memory = System.Text.RegularExpressions.Regex.Matches(ReadLog(), @"RAM privée (\d+) Mo, réservée (\d+) Mo").Select(m => (Used: int.Parse(m.Groups[1].Value), Reserved: int.Parse(m.Groups[2].Value))).ToList();
        int used = memory.Count == 0 ? 0 : memory.Max(m => m.Used), reserved = memory.Count == 0 ? 0 : memory.Max(m => m.Reserved);
        Console.WriteLine($"      ArxVoix après une phrase : au plus {used} Mo de RAM privée, {reserved} Mo réservés");
        Check("Voix : moins de 150 Mo de RAM pendant l'analyse", used is > 0 and < 150);
        Check("Voix : moins de 400 Mo réservés", reserved < 400);
        Check("Aucune erreur dans le journal après la voix", !ReadLog().Contains(" ERREUR "));
        settings.Update(s => s with { VoiceEnabled = false });
    }

    private long _spokenAt;

    private static int[] Listeners() => [.. Process.GetProcessesByName("ArxVoix").Select(p => p.Id)];

    /// <summary>Fait entendre une phrase, et rend les clips apparus.</summary>
    private string[] Spoken(string phrase, int clips, bool understood = true)
    {
        var before = Files();
        using var voice = Process.Start(new ProcessStartInfo(Path.Combine(appFolder, "ArxVoix.exe"), $"--fichier \"{Path.Combine(phrases, phrase + ".wav")}\"") { UseShellExecute = false })!;
        bool ended = voice.WaitForExit(30_000);
        _spokenAt = Stamp(Clock.Now);
        Check($"{phrase} : {(understood ? "compris" : "ignoré")} (code {(ended ? voice.ExitCode : -1)})", ended && voice.ExitCode == (understood ? 0 : 3));
        string[] created = clips > 0 ? WaitForFiles(before, clips, 20) : [];
        if (clips == 0)
        {
            Thread.Sleep(1200);
            created = [.. Files().Except(before)];
        }
        Check($"{phrase} : {clips} clip", created.Length == clips);
        if (clips > 0) Thread.Sleep(1500);
        return created;
    }

    /// <summary>L'interface installée : bibliothèque, éditeur, export sans perte, fermeture complète.</summary>
    private void InterfacePass()
    {
        Console.WriteLine();
        Console.WriteLine("Troisième passe : l'interface");
        FFmpegLibrary.Initialize(ffmpegFolder);
        string app = Path.Combine(appFolder, InterfaceWindow.FileName), thumbnails = Path.Combine(Data, "miniatures");
        int clips = Files().Length;
        using (var library = Process.Start(new ProcessStartInfo(app) { UseShellExecute = false })!)
        {
            var opened = Stopwatch.StartNew();
            var window = WindowOf(library, 20);
            Console.WriteLine($"      Fenêtre ouverte en {opened.ElapsedMilliseconds} ms");
            Check("La fenêtre s'ouvre", window != HWND.NULL);
            // Seules les vignettes visibles sont fabriquées : la première rangée au moins.
            Check("Les vignettes visibles apparaissent", Until(30, () => Directory.Exists(thumbnails) && Directory.GetFiles(thumbnails, "*.jpg.txt").Length >= Math.Min(3, clips)));
            Check("L'interface se déclare ouverte", InterfaceWindow.IsOpen);
            Photograph(window, "bibliotheque");
            using var meter = new ProcessMeter((uint)library.Id, withGpu: false);
            Console.WriteLine($"      RAM privée de l'interface : {meter.Read().PrivateWorkingSetMb:0} Mo");
            using (var second = Process.Start(new ProcessStartInfo(app) { UseShellExecute = false })!)
                Check("Un second lancement réveille le premier", second.WaitForExit(10_000) && second.ExitCode == 0 && !library.HasExited);
            CloseWindow(library, window);
        }

        string clip = Files().First(f => new FileInfo(f).Length > 100_000);
        using var editor = Process.Start(new ProcessStartInfo(app, $"\"{clip}\"") { UseShellExecute = false })!;
        var edited = WindowOf(editor, 20);
        Thread.Sleep(4000);
        Win32.SetForegroundWindow(edited);
        Photograph(edited, "editeur");
        var before = Files();
        Press('E', 0x11);
        string[] created = WaitForFiles(before, 1, 30);
        Check("Ctrl+E exporte le montage", created.Length == 1 && created[0].Contains("(montage)"));
        if (created.Length == 1)
        {
            string[] Facts(string file) => Tool("ffprobe", "-v", "error", "-show_entries", "stream=codec_type,codec_name", "-of", "csv=p=0", file).Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries);
            Check($"L'export garde vidéo et pistes ({string.Join(" ", Facts(created[0]))})", Facts(created[0]).SequenceEqual(Facts(clip)));
        }
        Press(0x20); // lecture
        Thread.Sleep(3000);
        Photograph(edited, "lecture");
        CloseWindow(editor, edited);
        Check("Aucun ffmpeg oublié", Process.GetProcessesByName("ffmpeg").Length == 0);
        CopyLogs();
        Check("Aucune erreur dans le journal de l'interface", !ReadLog().Contains(" ERREUR "));
    }

    /// <summary>Le vrai modèle, téléchargé comme le fait l'application, puis un clip transcrit par l'interface installée.</summary>
    private void SpeechPass()
    {
        Console.WriteLine();
        Console.WriteLine("Quatrième passe : la recherche par la parole");
        var model = new SpeechModel(AppPaths.SpeechModel, SpeechModelSource.Parakeet);
        var clock = Stopwatch.StartNew();
        using (var client = new HttpClient()) model.InstallAsync(client).GetAwaiter().GetResult();
        Console.WriteLine($"      Modèle téléchargé et installé en {clock.Elapsed.TotalSeconds:0} s");
        Check("Paroles : modèle téléchargé, vérifié et rangé", model.IsReady);

        const string game = "Jeu d'été";
        string folder = Path.Combine(_clips, game), clip = Path.Combine(folder, $"{game} 2027-01-01 12-00-00.mp4");
        Directory.CreateDirectory(folder);
        string[] roles = ["arx-mix", "arx-game", "arx-microphone", "arx-chat"];
        Tool("ffmpeg", ["-v", "error", "-y", "-f", "lavfi", "-i", "testsrc2=s=1280x720:r=30:d=12", "-f", "lavfi", "-i", "anoisesrc=color=pink:a=0.2:r=48000:d=12",
            "-i", Path.Combine(phrases, "parole-toi.wav"), "-i", Path.Combine(phrases, "parole-discord.wav"),
            "-filter_complex", "[2]aresample=48000,adelay=3000,apad=whole_dur=12,pan=stereo|c0=c0|c1=c0,asplit[mic][a];[3]aresample=48000,adelay=7000,apad=whole_dur=12,pan=stereo|c0=c0|c1=c0,asplit[chat][b];[1]pan=stereo|c0=c0|c1=c0,asplit[game][c];[a][b][c]amix=3:normalize=0[mix]",
            "-map", "0:v", "-map", "[mix]", "-map", "[game]", "-map", "[mic]", "-map", "[chat]", "-c:v", "libopenh264", "-b:v", "4M", "-g", "60", "-c:a", "aac",
            .. roles.SelectMany((r, i) => new[] { $"-metadata:s:a:{i}", $"handler_name={r}" }), "-t", "12", clip]);

        string transcripts = AppPaths.Transcripts;
        double most = 0;
        Transcript? said = null;
        clock.Restart();
        using (var library = Process.Start(new ProcessStartInfo(Path.Combine(appFolder, InterfaceWindow.FileName)) { UseShellExecute = false })!)
        {
            var window = WindowOf(library, 20);
            Check("Paroles : les clips sont écoutés fenêtre ouverte", Until(90, () =>
            {
                foreach (var worker in Process.GetProcessesByName("ArxTexte"))
                    try { using var meter = new ProcessMeter((uint)worker.Id, withGpu: false); most = Math.Max(most, meter.Read().PrivateWorkingSetMb); }
                    catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                said = new TranscriptStore(transcripts).Get(ClipFile.KeyOf(clip));
                return said is not null;
            }));
            Console.WriteLine($"      Transcrit {clock.Elapsed.TotalSeconds:0.0} s après l'ouverture. ArxTexte : au plus {most:0} Mo de RAM privée");
            Photograph(window, "paroles");
            CloseWindow(library, window);
        }
        foreach (var words in (said?.Words ?? []).GroupBy(w => w.Role)) Console.WriteLine($"      {words.Key} : {string.Join(" ", words.Select(w => w.Text))}");
        var found = said is null ? [] : SpeechSearch.Find(said, "quel clutch");
        Check("Paroles : « quel clutch » est retrouvé", found.Count == 1 && found[0].Role == AudioRole.Microphone);
        Check($"Paroles : au bon instant ({(found.Count > 0 ? found[0].Start : 0):0.00} s)", found.Count == 1 && found[0].Start is > 3.5 and < 4.3);
        Check("Paroles : Discord est séparé du micro", said is not null && SpeechSearch.Find(said, "bien joué") is [{ Role: AudioRole.Chat }]);
        Check("Paroles : ArxTexte ne survit pas à la fenêtre", Until(5, () => Process.GetProcessesByName("ArxTexte").Length == 0));
        CopyLogs();
        Check("Aucune erreur dans le journal après les paroles", !ReadLog().Contains(" ERREUR "));
        model.Remove();
    }

    private void CloseWindow(Process process, HWND window)
    {
        Win32.PostMessageW(window, WM.WM_CLOSE, 0, 0);
        Check("L'interface se ferme complètement", process.WaitForExit(10_000) && process.ExitCode == 0 && !InterfaceWindow.IsOpen);
        if (!process.HasExited) process.Kill();
    }

    /// <summary>
    /// Un vrai jeu Direct3D se fige 400 ms à chaque dizaine de secondes de l'horloge. La mesure gardée avec le
    /// clip doit montrer ces arrêts, au bon instant.
    /// </summary>
    private void FramesPass()
    {
        Console.WriteLine();
        Console.WriteLine("Mesure des images par seconde");
        string user = FrameTracing.CurrentUser, group = @"Performance Log Users";
        bool Member() => SystemTool("net", "localgroup", group).Contains(Environment.UserName, StringComparison.OrdinalIgnoreCase);
        int Rights(string order) { using var p = Process.Start(new ProcessStartInfo(Agent, [order, user]) { UseShellExecute = false })!; p.WaitForExit(15_000); return p.ExitCode; }
        bool before = Member();
        Check("FPS : l'autorisation s'ajoute", Rights("--autoriser-fps") == 0 && Member());
        Check("FPS : l'autorisation se retire", Rights("--retirer-fps") == 0 && !Member());
        Console.WriteLine($"      Membre du groupe au départ : {before}. Ce compte est administrateur : la mesure lui est permise ({FrameTracing.Allowed}).");

        new SettingsStore(Path.Combine(Data, "reglages.json")).Update(s => s with { Target = CaptureTarget.Auto, BufferMode = BufferMode.Disk, VoiceEnabled = false, MeasureFrames = true });
        using var agent = Process.Start(new ProcessStartInfo(Agent, "--demarrage") { UseShellExecute = false })!;
        using var game = Process.Start(new ProcessStartInfo(gameExe, "--direct3d") { UseShellExecute = false })!;
        try
        {
            Check("FPS : PresentMon démarre avec le jeu", Until(20, () => Process.GetProcessesByName("PresentMon").Length == 1));
            Thread.Sleep(5000);
            if (Process.GetProcessesByName("PresentMon") is [var tool, ..])
            {
                using var meter = new ProcessMeter((uint)tool.Id, withGpu: false);
                using var mine = new ProcessMeter((uint)agent.Id, withGpu: false);
                meter.Read(); mine.Read();
                Thread.Sleep(15_000);
                var (other, self) = (meter.Read(), mine.Read());
                Console.WriteLine($"      PresentMon : {other.PrivateWorkingSetMb:0.0} Mo de RAM privée, {other.CpuPercent:0.00} % du processeur. Agent : {self.PrivateWorkingSetMb:0.0} Mo, {self.CpuPercent:0.00} %");
                Check("FPS : agent et PresentMon restent sous 150 Mo ensemble", other.PrivateWorkingSetMb + self.PrivateWorkingSetMb < 150);
            }
            var files = Files();
            long pressed = Clock.Now;
            Press(F8);
            string[] created = WaitForFiles(files, 1, 20);
            Check("FPS : un clip", created.Length == 1);
            if (created.Length == 0) return;
            FrameTrack? track = null;
            Check("FPS : la mesure est gardée avec le clip", Until(12, () => (track = new FrameStore(AppPaths.Frames).Get(ClipFile.KeyOf(created[0]))) is not null));
            if (track is null) return;
            double length = double.Parse(Tool("ffprobe", "-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", created[0]).Trim(), CultureInfo.InvariantCulture);
            Console.WriteLine($"      {track.Times.Length} images sur {length:0.0} s, {track.Average:0} FPS, 1 % bas {track.Low:0}, freezes : {string.Join(", ", track.Freezes.Select(f => $"{f.Start:0.00} s ({f.Milliseconds:0} ms)"))}");
            Check("FPS : la mesure couvre tout le clip", track.Times[0] < 0.5 && track.Times[^1] > length - 0.6);
            // Le clip finit à l'appui : on en déduit où tombe chaque dizaine de secondes.
            long start = pressed - Clock.Seconds(length);
            var expected = new List<double>();
            for (long t = (start / Clock.Seconds(10) + 1) * Clock.Seconds(10); t < pressed - Clock.Seconds(0.6); t += Clock.Seconds(10)) expected.Add(Clock.ToSeconds(t - start));
            var long400 = track.Freezes.Where(f => f.Milliseconds is > 380 and < 600).ToList();
            Check($"FPS : chaque arrêt est trouvé à sa place (attendus : {string.Join(", ", expected.Select(e => $"{e:0.00} s"))})",
                expected.Count > 0 && expected.All(e => long400.Any(f => Math.Abs(f.Start - e) < 0.25)));
        }
        finally
        {
            game.Kill();
            Quit(agent);
        }
        Check("FPS : PresentMon ne survit pas", Until(6, () => Process.GetProcessesByName("PresentMon").Length == 0));
        Check("FPS : aucune session de traçage oubliée", !SystemTool("logman", "query", "-ets").Contains("ArxRewind"));
        Check("FPS : aucun fichier de travail oublié", !Directory.Exists(AppPaths.LiveFrames) || Directory.GetFiles(AppPaths.LiveFrames).Length == 0);
        Check("Aucune erreur dans le journal après les FPS", !ReadLog().Contains(" ERREUR "));
        foreach (string line in ReadLog().Split('\n').Where(l => l.Contains("fluidité") || l.Contains("presentmon"))) Console.WriteLine($"      {line.Trim()}");
    }

    private static string SystemTool(string name, params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(name, arguments) { UseShellExecute = false, RedirectStandardOutput = true })!;
        string text = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return text;
    }

    private static bool Until(double seconds, Func<bool> done)
    {
        var limit = Stopwatch.StartNew();
        while (!done())
        {
            if (limit.Elapsed.TotalSeconds > seconds) return false;
            Thread.Sleep(100);
        }
        return true;
    }

    private static HWND WindowOf(Process process, int seconds)
    {
        Until(seconds, () =>
        {
            process.Refresh();
            return process.HasExited || process.MainWindowHandle != 0;
        });
        return process.HasExited ? HWND.NULL : (HWND)(void*)process.MainWindowHandle;
    }

    /// <summary>Copie à l'écran ce que verrait une personne.</summary>
    private void Photograph(HWND window, string name)
    {
        if (window == HWND.NULL) return;
        Thread.Sleep(800);
        RECT area;
        Win32.GetWindowRect(window, &area);
        int width = area.right - area.left, height = area.bottom - area.top;
        var screen = Win32.GetDC(HWND.NULL);
        var memory = Win32.CreateCompatibleDC(screen);
        BITMAPINFO info = default;
        info.bmiHeader = new BITMAPINFOHEADER { biSize = (uint)sizeof(BITMAPINFOHEADER), biWidth = width, biHeight = -height, biPlanes = 1, biBitCount = 32 };
        void* pixels;
        var bitmap = Win32.CreateDIBSection(screen, &info, 0, &pixels, HANDLE.NULL, 0);
        var previous = Win32.SelectObject(memory, bitmap);
        Win32.BitBlt(memory, 0, 0, width, height, screen, area.left, area.top, 0x00CC0020);
        Win32.GdiFlush();
        PngFile.Write(Path.Combine(output, $"ecran-{name}.png"), (byte*)pixels, width * 4, width, height);
        Win32.SelectObject(memory, previous);
        Win32.DeleteObject(bitmap);
        Win32.DeleteDC(memory);
        Win32.ReleaseDC(HWND.NULL, screen);
    }

    /// <summary>Le jeu change de résolution en cours de partie : la vidéo suit, sans bandes noires.</summary>
    private void Resize(Process game)
    {
        game.Refresh();
        var window = (HWND)(void*)game.MainWindowHandle;
        RECT area;
        Win32.GetWindowRect(window, &area);
        Win32.SetWindowPos(window, HWND.NULL, 0, 0, area.right - area.left, area.bottom - area.top + 60, SWP.SWP_NOMOVE | SWP.SWP_NOZORDER);
        Thread.Sleep((BufferSeconds + 9) * 1000);
        SingleClip("Après un changement de résolution", F8);
        string last = Files().OrderBy(File.GetCreationTimeUtc).Last();
        string size = Tool("ffprobe", "-v", "error", "-show_entries", "stream=width,height", "-of", "csv=p=0", last).Trim();
        Check($"Après un changement de résolution : nouvelle taille ({size})", size == "960,600");
    }

    private Process? _discord;

    /// <summary>Pistes séparées et synchro : le bip tombe quand le code-barres affiche une seconde entière.</summary>
    private void Sound(string file)
    {
        string tracks = Tool("ffprobe", "-v", "error", "-select_streams", "a", "-show_entries", "stream_tags=handler_name", "-of", "csv=p=0", file)
            .ReplaceLineEndings(" ").Trim();
        Check($"Son : quatre pistes ({tracks})", tracks == "arx-mix arx-game arx-microphone arx-chat");
        if (!Arx.Windows.Audio.AudioDevices.HasOutput())
        {
            Console.WriteLine("[NON VÉRIFIÉ] Contenu et synchro du son : aucune sortie audio sur cette machine. À essayer sur un vrai PC.");
            return;
        }
        long start = ReadTimes(file)[0];
        CheckBeeps("jeu", file, 1, 1000, start, 0, 2500);
        CheckBeeps("Discord", file, 3, 2500, start, 500, 1000);
        CheckBeeps("mixage", file, 0, 1000, start, 0, null);
    }

    private void CheckBeeps(string name, string file, int track, double hertz, long videoStart, int offset, double? foreign)
    {
        const int rate = 48_000, window = 240;
        string raw = Path.Combine(output, "son.f32");
        Tool("ffmpeg", "-v", "error", "-y", "-i", file, "-map", $"0:a:{track}", "-af", "aresample=async=1:first_pts=0", "-ac", "1", "-f", "f32le", raw);
        byte[] bytes = File.ReadAllBytes(raw);
        var samples = new float[bytes.Length / 4];
        Buffer.BlockCopy(bytes, 0, samples, 0, samples.Length * 4);
        File.Delete(raw);

        double Power(int from, double frequency)
        {
            double re = 0, im = 0;
            for (int i = 0; i < window; i++)
            {
                double angle = 2 * Math.PI * frequency * i / rate;
                re += samples[from + i] * Math.Cos(angle);
                im += samples[from + i] * Math.Sin(angle);
            }
            return 2 * Math.Sqrt(re * re + im * im) / window;
        }

        var errors = new List<double>();
        double leak = 0;
        bool inside = false;
        for (int i = 0; i + window < samples.Length; i += 48)
        {
            bool loud = Power(i, hertz) > 0.15;
            if (loud && !inside)
            {
                double at = videoStart + (i + window / 2.0) * 1000 / rate - offset;
                double error = (at % 1000 + 1000) % 1000;
                if (i > 4800) errors.Add(error > 500 ? error - 1000 : error);
            }
            inside = loud;
            if (foreign is { } other) leak = Math.Max(leak, Power(i, other));
        }
        errors.Sort();
        double middle = errors.Count == 0 ? double.NaN : errors[errors.Count / 2];
        Console.WriteLine($"      Son {name} : {errors.Count} bips, écart avec l'image {(errors.Count == 0 ? "?" : $"{errors[0]:0} à {errors[^1]:0}")} ms, médiane {middle:0}, autre source {leak:0.000}");
        Check($"Son {name} : un bip par seconde ({errors.Count})", errors.Count is >= 12 and <= 17);
        Check($"Son {name} : synchronisé avec l'image ({middle:0} ms)", Math.Abs(middle) <= 60);
        if (foreign is not null) Check($"Son {name} : rien des autres programmes ({leak:0.000})", leak < 0.02);
    }

    private void SingleClip(string name, int key, params int[] modifiers)
    {
        var before = Files();
        long pressed = Press(key, modifiers);
        string[] created = WaitForFiles(before, 1, 15);
        Check($"{name} : un clip et un seul", created.Length == 1);
        if (created.Length == 0) return;
        Verify(name, created[0], pressed);
        Thread.Sleep(1500);
    }

    /// <summary>Cinq appuis pendant que les sauvegardes précédentes sont encore en cours.</summary>
    private void Burst()
    {
        var before = Files();
        var presses = new List<long>();
        for (int i = 0; i < 5; i++)
        {
            presses.Add(Press(F8));
            Thread.Sleep(1200);
        }
        string[] created = WaitForFiles(before, 5, 30);
        Check($"Cinq appuis rapprochés : cinq clips (obtenus : {created.Length})", created.Length == 5);
        for (int i = 0; i < Math.Min(created.Length, presses.Count); i++) Verify($"Rafale {i + 1}", created[i], presses[i]);
    }

    private void Recording()
    {
        var before = Files();
        Press(F9, Alt);
        Thread.Sleep(6000);
        long stopped = Press(F9, Alt);
        string[] created = WaitForFiles(before, 1, 15);
        Check("Enregistrement manuel : un fichier", created.Length == 1);
        if (created.Length == 0) return;
        Thread.Sleep(1500);
        var times = ReadTimes(created[0]);
        double seconds = times.Count == 0 ? 0 : (times[^1] - times[0]) / 1000.0;
        Check($"Enregistrement manuel : durée correcte ({seconds:0.00} s pour 6 s)", seconds is > 5 and < 7.5);
        Check("Enregistrement manuel : va jusqu'à l'arrêt", times.Count > 0 && Math.Abs(times[^1] - Stamp(stopped)) < 400);
    }

    private void Screenshot()
    {
        Press(F10, Alt);
        string[] pictures = [];
        for (int i = 0; i < 50 && pictures.Length == 0; i++)
        {
            Thread.Sleep(200);
            pictures = Directory.Exists(_clips) ? Directory.GetFiles(_clips, "*.png", SearchOption.AllDirectories) : [];
        }
        Check("Capture d'écran : un fichier", pictures.Length == 1);
        if (pictures.Length == 0) return;
        Thread.Sleep(500);
        string size = Tool("ffprobe", "-v", "error", "-show_entries", "stream=width,height", "-of", "csv=p=0", pictures[0]).Trim();
        Check($"Capture d'écran : taille du jeu ({size})", size == "960,540");
    }

    private void Measure()
    {
        string report = Path.Combine(output, "mesure.txt");
        using var tool = Process.Start(new ProcessStartInfo(Path.Combine(appFolder, "ArxMesure.exe"), $"--auto --secondes 30 --rapport \"{report}\"") { UseShellExecute = false })!;
        Check("L'outil de mesure se termine", tool.WaitForExit(60_000));
        Check("L'outil de mesure produit un rapport", File.Exists(report));
        Check("Budget de 150 Mo tenu sur cette machine", tool.HasExited && tool.ExitCode == 0);
    }

    private void AfterGameClosed(Process game)
    {
        game.CloseMainWindow();
        game.WaitForExit(5000);
        long closed = Clock.Now;
        Thread.Sleep(3000);
        var before = Files();
        Press(F8);
        string[] created = WaitForFiles(before, 1, 15);
        Check("F8 juste après la fermeture du jeu : clip gardé", created.Length == 1);
        if (created.Length == 0) return;
        var times = ReadTimes(created[0]);
        Check("Ce clip va jusqu'à la fermeture", times.Count > 0 && Math.Abs(times[^1] - Stamp(closed)) < 600);
    }

    private void Verify(string name, string file, long pressed)
    {
        var times = ReadTimes(file);
        if (times.Count < 10)
        {
            Check($"{name} : images lisibles ({times.Count})", false);
            return;
        }
        long end = times[^1] - Stamp(pressed);
        double seconds = (times[^1] - times[0]) / 1000.0;
        int backwards = times.Zip(times.Skip(1)).Count(p => p.Second < p.First);
        double worstGap = times.Zip(times.Skip(1)).Max(p => p.Second - p.First);
        int distinct = times.Distinct().Count();
        Console.WriteLine($"      {Path.GetFileName(file)} : {times.Count} images, {distinct} différentes, {seconds:0.00} s, " +
                          $"dernière image à {end:+0;-0} ms de l'appui, plus grand saut {worstGap:0} ms");
        Check($"{name} : s'arrête à l'instant de l'appui ({end:+0;-0} ms)", Math.Abs(end) <= 150);
        Check($"{name} : dure ce qui est demandé ({seconds:0.0} s)", seconds is >= BufferSeconds - 0.3 and <= BufferSeconds + 2.6);
        Check($"{name} : images dans l'ordre", backwards == 0);
        Check($"{name} : aucun trou de plus d'une seconde", worstGap < 1000);
    }

    /// <summary>Décode le fichier et lit le code-barres de chaque image.</summary>
    private List<long> ReadTimes(string file)
    {
        const int width = 240, bits = 24, block = 10;
        string[] size = Tool("ffprobe", "-v", "error", "-show_entries", "stream=width,height", "-of", "csv=p=0", file).Trim().Split(',');
        int height = size.Length < 2 ? 135 : int.Parse(size[1], CultureInfo.InvariantCulture) * width / int.Parse(size[0], CultureInfo.InvariantCulture);
        string raw = Path.Combine(output, "decode.gray");
        Tool("ffmpeg", "-v", "error", "-y", "-i", file, "-fps_mode", "passthrough", "-vf", $"scale={width}:{height}:flags=area", "-pix_fmt", "gray", "-f", "rawvideo", raw);
        var times = new List<long>();
        var image = new byte[width * height];
        using (var stream = File.OpenRead(raw))
        {
            while (stream.ReadAtLeast(image, image.Length, throwOnEndOfStream: false) == image.Length)
            {
                long value = 0;
                bool valid = true;
                for (int bit = 0; bit < bits; bit++)
                {
                    int x = bit * block + block / 2;
                    int direct = image[(2 + 5) * width + x], inverse = image[(2 + 15) * width + x];
                    if (Math.Abs(direct - inverse) < 60) valid = false;
                    if (direct > inverse) value |= 1L << bit;
                }
                if (valid) times.Add(value);
            }
        }
        File.Delete(raw);
        return times;
    }

    private static long Stamp(long ticks) => ticks / Clock.TicksPerMillisecond & (1 << 24) - 1;

    private static long Press(int key, params int[] modifiers)
    {
        foreach (int modifier in modifiers) Send(modifier, false);
        if (modifiers.Length > 0) Thread.Sleep(30);
        long now = Clock.Now;
        Send(key, false);
        Thread.Sleep(40);
        Send(key, true);
        foreach (int modifier in modifiers) Send(modifier, true);
        return now;
    }

    private static void Send(int key, bool up)
    {
        INPUT input = default;
        input.type = INPUT.INPUT_KEYBOARD;
        input.ki.wVk = (ushort)key;
        input.ki.wScan = (ushort)Win32.MapVirtualKeyW((uint)key, 0);
        input.ki.dwFlags = up ? 0x2u : 0u;
        if (Win32.SendInput(1, &input, sizeof(INPUT)) != 1) Console.WriteLine("      SendInput refusé par Windows");
    }

    private static string ForegroundTitle()
    {
        char* text = stackalloc char[200];
        int length = Win32.GetWindowTextW(Win32.GetForegroundWindow(), text, 200);
        return new string(text, 0, length);
    }

    private string[] Files() => Directory.Exists(_clips) ? [.. Directory.GetFiles(_clips, "*.mp4", SearchOption.AllDirectories).Order()] : [];

    private string[] WaitForFiles(string[] before, int count, int seconds)
    {
        var limit = Stopwatch.StartNew();
        string[] created = [];
        while (limit.Elapsed.TotalSeconds < seconds)
        {
            created = [.. Files().Except(before).OrderBy(File.GetCreationTimeUtc)];
            if (created.Length >= count) break;
            Thread.Sleep(200);
        }
        Thread.Sleep(500);
        return [.. Files().Except(before).OrderBy(File.GetCreationTimeUtc)];
    }

    private static string ReadLog()
    {
        var text = new StringBuilder();
        foreach (string file in Directory.GetFiles(Path.Combine(Data, "journaux")))
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            text.Append(new StreamReader(stream).ReadToEnd());
        }
        return text.ToString();
    }

    private void WaitForLog(string text, int seconds)
    {
        for (int i = 0; i < seconds * 5; i++)
        {
            if (ReadLog().Contains(text)) return;
            Thread.Sleep(200);
        }
        Check($"Le journal annonce « {text} »", false);
    }

    private void CopyLogs()
    {
        string target = Directory.CreateDirectory(Path.Combine(output, "journaux")).FullName;
        foreach (string file in Directory.GetFiles(Path.Combine(Data, "journaux"))) File.Copy(file, Path.Combine(target, Path.GetFileName(file)), true);
    }

    private string Tool(string name, params string[] arguments)
    {
        var start = new ProcessStartInfo(Path.Combine(ffmpegFolder, name + ".exe")) { RedirectStandardOutput = true, UseShellExecute = false };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        string text = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return text;
    }

    private void Check(string what, bool ok)
    {
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[{(ok ? " OK " : "NON ")}] {what}"));
        if (!ok) _failures.Add(what);
    }
}
