using Arx.Core.Config;
using Arx.Core.Library;
using Arx.Core.Util;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Threading;

namespace Arx.Studio;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        Log.Open(AppPaths.Logs, "interface");
#if WINDOWS
        using var single = new Arx.Windows.Shell.InterfaceWindow.Claim();
        if (!single.IsFirst) return 0;
        ISystemServices services = new WindowsServices();
#else
        ISystemServices services = new PortableServices();
#endif
        try
        {
            Log.Info("interface", $"Ouverture, processus {Environment.ProcessId}");
            var studio = new Studio(new SettingsStore(AppPaths.Settings), new LibraryStore(AppPaths.Library).Load(), new FFmpegTool(AppContext.BaseDirectory), services);
            Thumbnails.Clean(AppPaths.Work, TimeSpan.FromDays(1));
            Thumbnails.Clean(AppPaths.Thumbnails, TimeSpan.FromDays(60));
            StudioApp.Studio = studio;
            Look.Motion = services.Motion;
            var builder = AppBuilder.Configure<StudioApp>().UsePlatformDetect().WithInterFont();
#if WINDOWS
            builder.AfterSetup(_ => single.Shown += () => Dispatcher.UIThread.Post(StudioApp.BringToFront));
#endif
            return builder.StartWithClassicDesktopLifetime(args);
        }
        catch (Exception e)
        {
            Log.Error("interface", "Arrêt inattendu", e);
            return 1;
        }
        finally
        {
            Log.Info("interface", "Fermée");
        }
    }
}

internal sealed class StudioApp : Application
{
    public static Studio? Studio { get; set; }

    public override void Initialize()
    {
        Look.Apply(this);
        Resources["ContentControlThemeFontFamily"] = FontFamily.Parse("fonts:Inter#Inter, $Default");
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            Log.Error("interface", "Erreur inattendue", e.Exception);
            e.Handled = true;
        };
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop && Studio is { } studio)
        {
            var window = new MainWindow(studio);
            desktop.MainWindow = window;
            // « Ouvrir avec » : un clip passé en argument s'ouvre dans l'éditeur.
            if (desktop.Args is [var path, ..] && Path.GetExtension(path).Equals(".mp4", StringComparison.OrdinalIgnoreCase) && ClipFile.FromPath(path) is { } clip) window.OpenEditor(clip);
        }
        base.OnFrameworkInitializationCompleted();
    }

    public static void BringToFront()
    {
        if ((Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow is not { } window) return;
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }
}
