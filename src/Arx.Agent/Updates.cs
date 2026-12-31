using Arx.Core.Config;
using System.Diagnostics;
using Arx.Core.Util;
using Velopack;
using Velopack.Sources;

namespace Arx.Agent;

internal enum UpdateCheck { None, Ready, NotInstalled, Failed }

/// <summary>
/// Mises à jour depuis GitHub Releases. Le travail se fait dans un processus à part, fermé aussitôt :
/// le client réseau ne reste jamais en mémoire dans l'agent.
/// </summary>
internal static class Updates
{
    public const string CheckArgument = "--chercher-maj";
    public const string InstallArgument = "--installer-maj";
    public const string AfterUpdateArgument = "--apres-maj";
    private const string Repository = "https://github.com/Minuitrx/arx-rewind";
    private const string ReadyPrefix = "PRETE ";
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromMinutes(10);

    /// <summary>Lance la recherche et le téléchargement. Appelé par l'agent, sur un fil secondaire.</summary>
    public static (UpdateCheck Result, string Version) Check()
    {
        try
        {
            var start = new ProcessStartInfo(Environment.ProcessPath!, CheckArgument)
            {
                RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true,
            };
            using var child = Process.Start(start) ?? throw new InvalidOperationException("Processus non lancé.");
            var output = child.StandardOutput.ReadToEndAsync();
            if (!child.WaitForExit(CheckTimeout))
            {
                child.Kill();
                Log.Warn("maj", "Recherche trop longue, abandonnée.");
                return (UpdateCheck.Failed, "");
            }
            string answer = output.GetAwaiter().GetResult().Trim();
            if (child.ExitCode == (int)UpdateCheck.Ready && answer.StartsWith(ReadyPrefix, StringComparison.Ordinal))
                return (UpdateCheck.Ready, answer[ReadyPrefix.Length..].Trim());
            return (Enum.IsDefined((UpdateCheck)child.ExitCode) ? (UpdateCheck)child.ExitCode : UpdateCheck.Failed, "");
        }
        catch (Exception e)
        {
            Log.Error("maj", "Recherche impossible", e);
            return (UpdateCheck.Failed, "");
        }
    }

    /// <summary>Prépare l'installation. L'agent doit ensuite se fermer.</summary>
    public static bool StartInstall()
    {
        try
        {
            var start = new ProcessStartInfo(Environment.ProcessPath!, $"{InstallArgument} {Environment.ProcessId}") { UseShellExecute = false };
            using var child = Process.Start(start);
            return child is not null;
        }
        catch (Exception e)
        {
            Log.Error("maj", "Installation non lancée", e);
            return false;
        }
    }

    private static UpdateManager Manager()
    {
        // Velopack refuse de travailler sans cette initialisation. Elle reste dans le processus enfant.
        VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
        return new UpdateManager(new GithubSource(Repository, null, false));
    }

    /// <summary>Processus enfant : cherche, télécharge, répond sur la sortie standard.</summary>
    public static int RunCheck()
    {
        try
        {
            var manager = Manager();
            if (!manager.IsInstalled) return (int)UpdateCheck.NotInstalled;
            var update = manager.CheckForUpdatesAsync().GetAwaiter().GetResult();
            if (update is null)
            {
                Log.Info("maj", $"À jour ({manager.CurrentVersion}).");
                return (int)UpdateCheck.None;
            }
            Log.Info("maj", $"Version {update.TargetFullRelease.Version} trouvée, téléchargement.");
            manager.DownloadUpdatesAsync(update).GetAwaiter().GetResult();
            Console.Out.WriteLine(ReadyPrefix + update.TargetFullRelease.Version);
            Console.Out.Flush();
            return (int)UpdateCheck.Ready;
        }
        catch (Exception e)
        {
            Log.Error("maj", "Recherche impossible", e);
            return (int)UpdateCheck.Failed;
        }
    }

    /// <summary>Processus enfant : attend la fermeture propre de l'agent, puis laisse Velopack remplacer les fichiers.</summary>
    public static int RunInstall(int agentProcess)
    {
        try
        {
            try
            {
                using var agent = Process.GetProcessById(agentProcess);
                if (!agent.WaitForExit(TimeSpan.FromMinutes(3)))
                {
                    Log.Error("maj", "L'agent ne s'est pas fermé, mise à jour reportée.");
                    return 1;
                }
            }
            catch (ArgumentException)
            {
                // Déjà fermé.
            }

            var manager = Manager();
            var asset = manager.UpdatePendingRestart;
            if (asset is null)
            {
                Log.Warn("maj", "Aucune mise à jour téléchargée, relance de l'agent.");
                using var restarted = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, StartArguments.Quiet) { UseShellExecute = false });
                return 1;
            }
            Log.Info("maj", $"Installation de la version {asset.Version}.");
            manager.WaitExitThenApplyUpdates(asset, silent: true, restart: true, [AfterUpdateArgument]);
            return 0;
        }
        catch (Exception e)
        {
            Log.Error("maj", "Installation impossible", e);
            return 1;
        }
    }

    /// <summary>Une version n'est installée automatiquement qu'une fois : un échec ne boucle pas.</summary>
    public static bool WasAttempted(string version)
    {
        try { return File.Exists(AppPaths.UpdateState) && File.ReadAllText(AppPaths.UpdateState).Trim() == version; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }

    public static void MarkAttempted(string version)
    {
        try { File.WriteAllText(AppPaths.UpdateState, version); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("maj", e.Message); }
    }
}
