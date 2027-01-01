using System.Diagnostics;
using System.Text;
using Arx.Core.Audio;
using Arx.Core.Config;
using Arx.Core.Util;
using Arx.Core.Voice;
using Arx.Windows;
using Arx.Windows.Audio;
using Arx.Windows.Diagnostics;
using Arx.Windows.Shell;
using TerraFX.Interop.Windows;
using Win32 = TerraFX.Interop.Windows.Windows;

// La commande vocale vit dans son propre programme : sa mémoire ne pèse jamais sur l'agent.
//   ArxVoix --agent <processus>   écoute le micro tant que l'agent vit
//   ArxVoix --fichier <son.wav>   traite un fichier à la place du micro, pour les tests
//   ArxVoix --mots <mots…>        code 0 si tous les mots sont connus, sinon les écrit dans --sortie
internal static class Program
{
    private static int Main(string[] args)
    {
        Directory.SetCurrentDirectory(AppContext.BaseDirectory);
        // Sa bibliothèque de calcul réserve sinon 128 Mo par cœur. Un seul fil suffit, et laisse les autres au jeu.
        Environment.SetEnvironmentVariable("OPENBLAS_NUM_THREADS", "1");
        var settings = new SettingsStore(AppPaths.Settings).Current;
        bool french = settings.VoiceIsFrench(WindowsIntegration.SystemIsFrench);
        switch (args.FirstOrDefault())
        {
            case "--mots" when args.Length > 2:
                return CheckWords(french, args[1], args[2..]);
            case "--agent" when args.Length > 1 && int.TryParse(args[1], out int agent):
                Log.Open(AppPaths.Logs, "voix");
                try { return Guard(() => Listen(agent, settings, french)); }
                finally { Log.Close(); }
            case "--fichier" when args.Length > 1:
                Log.Open(AppPaths.Logs, "voix");
                try { return Guard(() => ReadFile(args[1], settings, french)); }
                finally { Log.Close(); }
            default:
                return 2;
        }
    }

    private static int Guard(Func<int> work)
    {
        try
        {
            return work();
        }
        catch (Exception e)
        {
            Log.Error("voix", "Arrêt de la commande vocale", e);
            AgentWindow.SendVoice(VoiceStatus.Failed);
            return 1;
        }
    }

    private static int CheckWords(bool french, string output, string[] words)
    {
        using var model = new VoskModel(VoskModel.PathFor(french));
        string[] unknown = [.. words.Where(w => !model.Knows(w))];
        File.WriteAllLines(output, unknown, new UTF8Encoding(false));
        return unknown.Length == 0 ? 0 : 1;
    }

    private static VoicePhrases Phrases(VoskModel model, Settings settings, bool french)
    {
        // Un mot inconnu ferait ignorer la phrase en silence : autant le dire dans le journal.
        var wanted = VoicePhrases.Normalize(settings.VoicePhrases).ToList();
        var usable = wanted.Where(p => p.Split(' ').All(model.Knows)).ToList();
        foreach (string phrase in wanted.Except(usable)) Log.Warn("voix", $"Phrase ignorée, un de ses mots est inconnu : « {phrase} »");
        return new VoicePhrases(french, usable);
    }

    private static unsafe int Listen(int agentId, Settings settings, bool french)
    {
        using var agent = Process.GetProcessById(agentId);
        Win32.CoInitializeEx(null, (uint)COINIT.COINIT_MULTITHREADED);
        long started = Clock.Now;
        using var model = new VoskModel(VoskModel.PathFor(french));
        var phrases = Phrases(model, settings, french);
        string grammar = phrases.Grammar();
        Log.Info("voix", $"Modèle {(french ? "français" : "anglais")} chargé en {(Clock.Now - started) / Clock.TicksPerMillisecond} ms.");

        string problem = "";
        while (!agent.HasExited)
        {
            try
            {
                using var microphone = new VoiceMicrophone(settings.MicrophoneDevice);
                using var listener = new VoskListener(model, AudioFormat.Rate, grammar);
                problem = "";
                Log.Info("voix", "Micro à l'écoute.");
                AgentWindow.SendVoice(VoiceStatus.Listening);
                while (microphone.Pump(block => Hear(listener.Feed(block), phrases, microphone.Origin)))
                    if (agent.WaitForExit(40)) return 0;
                // Casque débranché ou mise en veille : on rouvre d'abord, on n'alerte que si c'est impossible.
                Log.Info("voix", "Micro perdu, reconnexion.");
                if (agent.WaitForExit(500)) return 0;
                continue;
            }
            catch (Exception e) when (e is WindowsApiException or UnauthorizedAccessException)
            {
                if (e.Message != problem) Log.Warn("voix", $"Micro indisponible : {e.Message}");
                problem = e.Message;
            }
            AgentWindow.SendVoice(VoiceStatus.NoMicrophone);
            if (agent.WaitForExit(3000)) return 0;
        }
        return 0;
    }

    private static void Hear(IReadOnlyList<HeardWord>? words, VoicePhrases phrases, long origin)
    {
        // Seules les commandes vont au journal : ce qui se dit autour du micro ne regarde personne.
        if (words is null || phrases.Find(words) is not { } heard) return;
        long start = origin + Clock.Seconds(heard.Start);
        Log.Info("voix", $"« {heard.Text} » : {heard.Command.Action} {heard.Command.Seconds} s, compris {(Clock.Now - start) / Clock.TicksPerMillisecond} ms après le début de la phrase.");
        if (!AgentWindow.SendVoice(heard.Command, start)) Log.Warn("voix", "L'agent ne répond pas.");
    }

    private static int ReadFile(string path, Settings settings, bool french)
    {
        float[] samples = WavFile.ReadMono(path, out int rate);
        using var model = new VoskModel(VoskModel.PathFor(french));
        var phrases = Phrases(model, settings, french);
        using var listener = new VoskListener(model, rate, phrases.Grammar());
        long origin = Clock.Now - Clock.Seconds((double)samples.Length / rate);
        int found = 0;
        void Take(IReadOnlyList<HeardWord>? words)
        {
            if (words is not null && phrases.Find(words) is not null) found++;
            Hear(words, phrases, origin);
        }
        foreach (float[] block in samples.Concat(new float[rate]).Chunk(rate / 25)) Take(listener.Feed(block));
        Take(listener.Finish());
        using var meter = new ProcessMeter((uint)Environment.ProcessId, withGpu: false);
        var use = meter.Read();
        Log.Info("voix", $"Fichier traité : {found} commande(s), RAM privée {use.PrivateWorkingSetMb:0} Mo, réservée {use.CommittedMb:0} Mo.");
        return found > 0 ? 0 : 3;
    }
}
