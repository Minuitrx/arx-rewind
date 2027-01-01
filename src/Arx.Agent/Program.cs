using Arx.Agent;
using Arx.Core;
using Arx.Core.Config;
using Arx.Core.Util;
using Arx.Windows.Shell;
using Velopack;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // Velopack rappelle l'exe pendant l'installation. Hors de ce cas, il n'est même pas initialisé.
        if (args.Length > 0 && args[0].StartsWith("--velo", StringComparison.OrdinalIgnoreCase))
        {
            VelopackApp.Build()
                .SetAutoApplyOnStartup(false)
                .OnBeforeUninstallFastCallback(_ => WindowsIntegration.SetAutostart(false, ""))
                .Run();
            return 0;
        }

        switch (args.FirstOrDefault())
        {
            case Updates.CheckArgument:
                Log.Open(AppPaths.Logs, "maj");
                return Updates.RunCheck();
            case Updates.InstallArgument when args.Length > 1 && int.TryParse(args[1], out int agent):
                Log.Open(AppPaths.Logs, "maj");
                return Updates.RunInstall(agent);
            case StartArguments.AllowFrames or StartArguments.ForbidFrames when args.Length > 1:
                return Arx.Windows.Diagnostics.FrameTracing.Change(args[1], args[0] == StartArguments.AllowFrames) ? 0 : 1;
            case StartArguments.Quit:
                return AgentWindow.Send(AgentCommand.Quit) ? 0 : 1;
            case StartArguments.Clip:
                return AgentWindow.Send(AgentCommand.Clip) ? 0 : 1;
        }

        using var single = new Mutex(false, @"Local\ArxRewind");
        if (!Acquire(single, afterUpdate: args.Contains(Updates.AfterUpdateArgument)))
        {
            if (!args.Contains(StartArguments.Quiet)) AgentWindow.Send(AgentCommand.Show);
            return 0;
        }
        try
        {
            return RunAgent(args);
        }
        finally
        {
            single.ReleaseMutex();
        }
    }

    private static bool Acquire(Mutex mutex, bool afterUpdate)
    {
        try { return mutex.WaitOne(afterUpdate ? 10_000 : 0); }
        catch (AbandonedMutexException) { return true; }
    }

    private static int RunAgent(string[] args)
    {
        Log.Open(AppPaths.Logs, "agent");
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Log.Error("agent", $"Arrêt brutal : {e.ExceptionObject}");
            Log.Close();
        };
        bool firstRun = !File.Exists(AppPaths.Settings);
        var settings = new SettingsStore(AppPaths.Settings);
        try
        {
            using var app = new AgentApp(settings, firstRun, args.Contains(StartArguments.Quiet), args.Contains(Updates.AfterUpdateArgument));
            app.Run();
            return 0;
        }
        catch (Exception e)
        {
            Log.Error("agent", "Démarrage impossible", e);
            var text = Strings.For(settings.Current.Language, WindowsIntegration.SystemIsFrench);
            WindowsIntegration.ShowError(text.StartFailedTitle, text.StartFailed(e.Message));
            return 1;
        }
        finally
        {
            Log.Close();
        }
    }
}
