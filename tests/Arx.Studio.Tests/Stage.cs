using System.Diagnostics;
using Arx.Core.Config;
using Arx.Core.Library;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Arx.Studio.Tests;

/// <summary>Un faux PC : dossier de clips réels produits par FFmpeg, réglages jetables, fenêtre sans écran.</summary>
internal static class Stage
{
    public static readonly string Root = FindRoot();
    public static readonly string Home = Path.Combine(Path.GetTempPath(), $"arx-studio-{Guid.NewGuid():N}");
    public static readonly string Clips = Path.Combine(Home, "clips");
    public static readonly FFmpegTool Tool;
    private static readonly HeadlessUnitTestSession Session;

    static Stage()
    {
        // Avant tout accès à AppPaths : rien ne doit toucher au vrai profil.
        Environment.SetEnvironmentVariable("XDG_DATA_HOME", Path.Combine(Home, "donnees"));
        Directory.CreateDirectory(Path.Combine(Home, "donnees"));
        Tool = new FFmpegTool(Path.Combine(Root, "third_party", "ffmpeg-linux64", "bin"));
        DateTime now = DateTime.Today.AddHours(21.4);
        Make("Counter-Strike 2", now, 12, "0x1b2a3a", "0xc98b4a");
        Make("Counter-Strike 2", now.AddMinutes(-9), 8, "0x33261c", "0xb8a37a");
        Make("Rocket League", now.AddMinutes(-52), 6, "0x103a5c", "0x7fd0ff");
        Make("Minecraft", now.AddDays(-1), 6, "0x24401c", "0x9ccf62");
        Make("Rocket League", now.AddDays(-1).AddMinutes(-20), 5, "0x2a1450", "0xff9d5c");
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { try { Directory.Delete(Home, true); } catch (IOException) { } };
        Session = HeadlessUnitTestSession.StartNew(typeof(TestApp));
    }

    private static string FindRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "ArxRewind.slnx"))) folder = folder.Parent;
        return folder?.FullName ?? throw new DirectoryNotFoundException("Racine du dépôt introuvable.");
    }

    private static void Make(string game, DateTime date, int seconds, string dark, string light)
    {
        string folder = Path.Combine(Clips, game);
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, $"{game} {date:yyyy-MM-dd HH-mm-ss}.mp4");
        string[] roles = ["arx-mix", "arx-game", "arx-microphone", "arx-chat"];
        Tool.RunAsync("ffmpeg", ["-v", "error", "-y",
            "-f", "lavfi", "-i", $"gradients=s=1280x720:r=60:d={seconds}:c0={dark}:c1={light}:c2={dark}:c3=black:n=4:speed=0.03:seed={game.Length + seconds}",
            "-f", "lavfi", "-i", $"aevalsrc='0.6*sin(700*t)*pow(abs(sin(2.1*t)),6)+0.05*sin(400*t)':s=48000:d={seconds}",
            "-map", "0:v", "-map", "1:a", "-map", "1:a", "-map", "1:a", "-map", "1:a", "-c:v", "libopenh264", "-b:v", "6M", "-g", "60", "-c:a", "aac",
            .. roles.SelectMany((r, i) => new[] { $"-metadata:s:a:{i}", $"handler_name={r}" }), "-shortest", file]).GetAwaiter().GetResult();
    }

    public static Studio NewStudio(bool french = true, string? clips = null, bool welcomed = true)
    {
        string folder = Path.Combine(Home, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var settings = new SettingsStore(Path.Combine(folder, "reglages.json"));
        settings.Update(s => s with { Welcomed = welcomed, ClipsFolder = clips ?? Clips, Language = french ? UiLanguage.French : UiLanguage.English });
        return new Studio(settings, new LibraryStore(Path.Combine(folder, "bibliotheque.json")).Load(), Tool, new PortableServices());
    }

    public static Task Run(Func<Task> test) => Session.Dispatch(async () => { await test(); return 0; }, CancellationToken.None);

    public static MainWindow Open(Studio studio)
    {
        var window = new MainWindow(studio);
        window.Show();
        // Pour des captures à montrer : ARX_NETTETE=2 double la finesse sans changer la mise en page.
        if (double.TryParse(Environment.GetEnvironmentVariable("ARX_NETTETE"), out double scale)) window.SetRenderScaling(scale);
        return window;
    }

    public static async Task Until(Func<bool> done, double seconds = 20)
    {
        var clock = Stopwatch.StartNew();
        while (!done())
        {
            Assert.True(clock.Elapsed.TotalSeconds < seconds, "Délai dépassé");
            await Task.Delay(20);
            Dispatcher.UIThread.RunJobs();
        }
    }

    public static async Task Settle(int milliseconds = 500)
    {
        await Task.Delay(milliseconds);
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }

    public static async Task Picture(MainWindow window, string name)
    {
        await Settle();
        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        if (Environment.GetEnvironmentVariable("ARX_IMAGES") is not { Length: > 0 } folder) return;
        Directory.CreateDirectory(folder);
        using var file = File.Create(Path.Combine(folder, name + ".png"));
        frame.Save(file, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }

    public static IEnumerable<T> All<T>(Visual root) where T : Visual => root.GetVisualDescendants().OfType<T>();

    public static Button Named(Visual root, string label) => All<Button>(root).First(b =>
        b.Content as string == label || Avalonia.Automation.AutomationProperties.GetName(b) == label || All<TextBlock>(b).Any(t => t.Text == label));

    public static void Click(Visual root, string label)
    {
        Named(root, label).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }
}

public class TestApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<StudioApp>().UseSkia().WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
