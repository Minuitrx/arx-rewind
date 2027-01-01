using System.Diagnostics;
using Arx.Core.Config;
using Arx.Core.Library;
using Arx.Core.Shield;

namespace Arx.Studio;

/// <summary>Sortie son de l'aperçu. Sa position sert d'horloge à l'image.</summary>
internal interface IAudioOutput : IDisposable
{
    /// <summary>Bloque tant que la sortie est pleine.</summary>
    void Write(ReadOnlySpan<float> stereo, CancellationToken cancel);
    double PlayedSeconds { get; }
}

internal interface IMicrophoneMeter : IDisposable
{
    /// <summary>Niveau de crête récent, de 0 à 1, après gain et réduction de bruit.</summary>
    double Level { get; }
    string? Problem { get; }
    void Update(Settings settings);
}

/// <summary>Ce que seul Windows sait faire.</summary>
internal interface ISystemServices
{
    bool SystemIsFrench { get; }
    void NotifyAgent();
    IReadOnlyList<(string Id, string Name)> Microphones();
    IMicrophoneMeter? OpenMeter(Settings settings);
    IAudioOutput OpenAudio();
    bool Recycle(string path);
    void Reveal(string path);

    /// <summary>Animations voulues par la personne, dans les réglages d'accessibilité de Windows.</summary>
    bool Motion { get; }

    /// <summary>Demandes à l'agent. Faux s'il ne tourne pas.</summary>
    bool ExportLogs();
    bool OpenMeasure();

    /// <summary>Un jeu tourne : toute analyse lourde doit attendre.</summary>
    bool GameRunning { get; }

    /// <summary>Windows laisse ce compte mesurer les images des jeux.</summary>
    bool CanMeasureFrames { get; }

    /// <summary>Donne ou retire ce droit. Windows demande une confirmation. Faux si elle est refusée.</summary>
    Task<bool> AllowFramesAsync(bool allow);

    /// <summary>Lecture du texte dans une image. Nul si Windows ne sait pas le faire.</summary>
    ITextReader? OpenTextReader();

    /// <summary>Le programme de transcription.</summary>
    ISpeechEngine OpenSpeech(string model, string ffmpeg) => new SpeechProcess(Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "ArxTexte.exe" : "ArxTexte"), model, ffmpeg);

    /// <summary>Pour les tests : vrai ou faux remplace la présence du modèle sur le disque.</summary>
    bool? SpeechReady => null;
    double SpeechPollSeconds => 3;

    /// <summary>Mots que le moteur vocal ne connaît pas. Nul si la vérification est impossible.</summary>
    Task<string[]?> UnknownVoiceWordsAsync(string[] words);
}

/// <summary>Version sans Windows, pour afficher et tester les écrans.</summary>
internal sealed class PortableServices(bool french = true) : ISystemServices
{
    public bool SystemIsFrench => french;
    public int Notifications { get; private set; }
    public void NotifyAgent() => Notifications++;
    public IReadOnlyList<(string, string)> Microphones() => [("a", "Micro-casque (HyperX Cloud II)"), ("b", "Webcam (C920)")];
    public IMicrophoneMeter? OpenMeter(Settings settings) => null;
    public IAudioOutput OpenAudio() => new SilentOutput();
    public bool Recycle(string path) { File.Delete(path); return true; }
    public void Reveal(string path) { }
    public bool Motion => true;
    public bool ExportLogs() => false;
    public bool OpenMeasure() => false;
    public bool GameRunning { get; set; }
    public bool CanMeasureFrames { get; set; }
    public Task<bool> AllowFramesAsync(bool allow) => Task.FromResult(true);
    public ITextReader? Reader { get; set; }
    public ITextReader? OpenTextReader() => Reader;
    public Func<ISpeechEngine>? Speech { get; set; }
    public ISpeechEngine OpenSpeech(string model, string ffmpeg) => Speech?.Invoke() ?? throw new InvalidOperationException("Aucun moteur.");
    public bool? SpeechReady => Speech is not null;
    public double SpeechPollSeconds => 0.05;
    public Task<string[]?> UnknownVoiceWordsAsync(string[] words) => Task.FromResult<string[]?>([.. words.Where(w => w.Contains("xyz"))]);
}

/// <summary>Consomme le son à vitesse réelle sans rien jouer : aussi utilisé si le PC n'a pas de sortie audio.</summary>
internal sealed class SilentOutput(double from = 0) : IAudioOutput
{
    private readonly Stopwatch _clock = new();
    private double _written;

    public double PlayedSeconds => from + Math.Min(_clock.Elapsed.TotalSeconds, Volatile.Read(ref _written));

    public void Write(ReadOnlySpan<float> stereo, CancellationToken cancel)
    {
        _clock.Start();
        Volatile.Write(ref _written, _written + stereo.Length / 2 / 48000.0);
        while (_written - _clock.Elapsed.TotalSeconds > 0.2 && !cancel.IsCancellationRequested) Thread.Sleep(5);
    }

    public void Dispose() { }
}

/// <summary>Ce que partagent toutes les pages.</summary>
internal sealed class Studio(SettingsStore settings, LibraryStore library, FFmpegTool tool, ISystemServices services)
{
    public SettingsStore Settings { get; } = settings;
    public LibraryStore Library { get; } = library;
    public FFmpegTool Tool { get; } = tool;
    public ISystemServices Services { get; } = services;
    public SpeechService Speech { get; } = new(services, tool);
    public Settings Current => Settings.Current;
    public string Version { get; } = System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(Studio).Assembly)?.InformationalVersion.Split('+')[0] ?? "";
    public UiText Text => new(Current.Language == UiLanguage.French || (Current.Language == UiLanguage.Auto && Services.SystemIsFrench));
    public string ClipsFolder => Current.ClipsFolder ?? AppPaths.DefaultClips;

    /// <summary>Change un réglage et prévient l'agent, qui l'applique aussitôt.</summary>
    public void Change(Func<Settings, Settings> change)
    {
        Settings.Reload();
        Settings.Update(change);
        Services.NotifyAgent();
    }
}
