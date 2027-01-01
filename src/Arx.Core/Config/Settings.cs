using System.Text.Json;
using System.Text.Json.Serialization;
using Arx.Core.Input;
using Arx.Core.Util;

namespace Arx.Core.Config;

public enum UiLanguage { Auto, French, English }
public enum BufferMode { Disk, Memory }
public enum VideoCodec { H264, Hevc, Av1 }
public enum VideoQuality { Light, Standard, High, Max }
public enum EncoderChoice { Auto, Amf, Nvenc, Qsv, Software }
public enum CaptureTarget { Auto, Window, Monitor }

public sealed record CustomGame
{
    public required string Exe { get; init; }
    public required string Name { get; init; }
}

/// <summary>Réglages de l'utilisateur, en JSON lisible et modifiable à la main.</summary>
public sealed record Settings
{
    public const int MinBufferSeconds = 15;
    public const int MaxBufferSeconds = 600;

    public UiLanguage Language { get; init; } = UiLanguage.Auto;

    /// <summary>L'accueil du premier lancement a été suivi jusqu'au bout.</summary>
    public bool Welcomed { get; init; }

    public int BufferSeconds { get; init; } = 30;
    public BufferMode BufferMode { get; init; } = BufferMode.Disk;

    public VideoCodec Codec { get; init; } = VideoCodec.H264;
    public VideoQuality Quality { get; init; } = VideoQuality.Standard;
    public EncoderChoice Encoder { get; init; } = EncoderChoice.Auto;
    public int Fps { get; init; } = 60;

    /// <summary>Hauteur maximale de l'image. 0 garde la taille d'origine.</summary>
    public int MaxHeight { get; init; } = 1440;

    public CaptureTarget Target { get; init; } = CaptureTarget.Auto;
    public bool CaptureDesktop { get; init; }
    public bool CaptureCursor { get; init; } = true;

    public string ClipHotkey { get; init; } = "F8";
    public string RecordingHotkey { get; init; } = "Alt+F9";
    public string ScreenshotHotkey { get; init; } = "Alt+F10";

    // Son
    public bool GameAudio { get; init; } = true;
    public bool MicrophoneAudio { get; init; } = true;
    public bool ChatAudio { get; init; } = true;

    /// <summary>Identifiant Windows du micro. Nul : celui choisi par défaut dans Windows.</summary>
    public string? MicrophoneDevice { get; init; }
    public double MicrophoneGainDb { get; init; }
    public bool NoiseReduction { get; init; }

    /// <summary>Touche à maintenir pour parler. Nul : le micro est toujours ouvert.</summary>
    public string? PushToTalkKey { get; init; }

    // Voix
    /// <summary>Commande vocale. Éteinte au départ : écouter le micro se choisit.</summary>
    public bool VoiceEnabled { get; init; }
    public UiLanguage VoiceLanguage { get; init; } = UiLanguage.Auto;

    /// <summary>Phrases personnelles qui gardent un clip, dites après « Arx ».</summary>
    public string[] VoicePhrases { get; init; } = [];

    /// <summary>Langue écoutée : celle choisie, sinon celle de l'application, sinon celle de Windows.</summary>
    public bool VoiceIsFrench(bool systemIsFrench) => (VoiceLanguage, Language) switch
    {
        (UiLanguage.French, _) or (UiLanguage.Auto, UiLanguage.French) => true,
        (UiLanguage.English, _) or (UiLanguage.Auto, UiLanguage.English) => false,
        _ => systemIsFrench,
    };

    /// <summary>
    /// Ce que le tampon retient. Avec la voix, on peut demander plus que la touche : cinq minutes sont
    /// gardées sur le disque. En mémoire vive, on s'en tient à la durée choisie.
    /// </summary>
    [JsonIgnore] public int KeptSeconds => VoiceEnabled && BufferMode == BufferMode.Disk ? Math.Max(BufferSeconds, 300) : BufferSeconds;

    /// <summary>Place maximale des clips, en Go. 0 : pas de limite.</summary>
    public int StorageLimitGb { get; init; }

    /// <summary>Taille visée par le partage, en Mo. 10 : limite de Discord sans abonnement.</summary>
    public int ShareTargetMb { get; init; } = 10;

    /// <summary>Pseudos et noms que le bouclier de partage doit chercher dans l'image.</summary>
    public string[] PrivateNames { get; init; } = [];

    /// <summary>Mesure des images par seconde. Éteinte au départ : Windows demande une autorisation.</summary>
    public bool MeasureFrames { get; init; }

    /// <summary>L'autorisation vient d'être donnée : elle agit à la prochaine ouverture de la session Windows.</summary>
    public bool FramesAllowed { get; init; }

    /// <summary>Dernière musique choisie pour un best-of.</summary>
    public string? BestOfMusic { get; init; }

    /// <summary>Dernière session dont le best-of a été proposé puis ouvert ou refusé.</summary>
    public DateTime? BestOfSeen { get; init; }

    /// <summary>Nom montré à tes amis quand tu leur envoies ta vue d'une action.</summary>
    public string? PlayerName { get; init; }

    public bool Sound { get; init; } = true;
    public bool Overlay { get; init; } = true;

    /// <summary>Dossier des clips. Nul : dossier Vidéos de l'utilisateur.</summary>
    public string? ClipsFolder { get; init; }

    public bool StartWithWindows { get; init; } = true;
    public bool AutoUpdate { get; init; } = true;

    public CustomGame[] CustomGames { get; init; } = [];
    public string[] IgnoredGames { get; init; } = [];

    /// <summary>Ramène toute valeur hors limites à une valeur utilisable.</summary>
    public Settings Normalized()
    {
        var defaults = new Settings();
        return this with
        {
            Language = Enum.IsDefined(Language) ? Language : defaults.Language,
            BufferMode = Enum.IsDefined(BufferMode) ? BufferMode : defaults.BufferMode,
            Codec = Enum.IsDefined(Codec) ? Codec : defaults.Codec,
            Quality = Enum.IsDefined(Quality) ? Quality : defaults.Quality,
            Encoder = Enum.IsDefined(Encoder) ? Encoder : defaults.Encoder,
            Target = Enum.IsDefined(Target) ? Target : defaults.Target,
            BufferSeconds = Math.Clamp(BufferSeconds, MinBufferSeconds, MaxBufferSeconds),
            Fps = Fps is 30 or 60 or 120 ? Fps : defaults.Fps,
            MaxHeight = MaxHeight == 0 ? 0 : Math.Clamp(MaxHeight, 480, 4320),
            ClipHotkey = IsKeyboard(ClipHotkey) ? ClipHotkey : defaults.ClipHotkey,
            RecordingHotkey = IsKeyboard(RecordingHotkey) ? RecordingHotkey : defaults.RecordingHotkey,
            ScreenshotHotkey = IsKeyboard(ScreenshotHotkey) ? ScreenshotHotkey : defaults.ScreenshotHotkey,
            MicrophoneDevice = string.IsNullOrWhiteSpace(MicrophoneDevice) ? null : MicrophoneDevice,
            MicrophoneGainDb = double.IsFinite(MicrophoneGainDb) ? Math.Clamp(MicrophoneGainDb, -20, 30) : 0,
            PushToTalkKey = Hotkey.TryParse(PushToTalkKey, out _) ? PushToTalkKey : null,
            ShareTargetMb = Math.Clamp(ShareTargetMb, 2, 500),
            PlayerName = string.IsNullOrWhiteSpace(PlayerName) ? null : PlayerName.Trim() is { Length: > 24 } name ? name[..24] : PlayerName.Trim(),
            StorageLimitGb = Math.Clamp(StorageLimitGb, 0, 100_000),
            PrivateNames = [.. (PrivateNames ?? []).Where(n => n is not null).Select(n => n.Trim()).Where(n => n.Length is >= 3 and <= 40).Distinct(StringComparer.OrdinalIgnoreCase).Take(30)],
            VoiceLanguage = Enum.IsDefined(VoiceLanguage) ? VoiceLanguage : defaults.VoiceLanguage,
            VoicePhrases = [.. Voice.VoicePhrases.Normalize((VoicePhrases ?? []).Where(p => p is not null)).Take(10)],
            ClipsFolder = string.IsNullOrWhiteSpace(ClipsFolder) ? null : ClipsFolder.Trim(),
            CustomGames = [.. (CustomGames ?? []).Where(g => !string.IsNullOrWhiteSpace(g?.Exe) && !string.IsNullOrWhiteSpace(g.Name))],
            IgnoredGames = [.. (IgnoredGames ?? []).Where(e => !string.IsNullOrWhiteSpace(e))],
        };
    }

    private static bool IsKeyboard(string? text) => Hotkey.TryParse(text, out var key) && !key.IsMouse;

    public HotkeyMap BuildHotkeys()
    {
        Hotkey.TryParse(ClipHotkey, out var clip);
        Hotkey.TryParse(RecordingHotkey, out var recording);
        Hotkey.TryParse(ScreenshotHotkey, out var screenshot);
        return new HotkeyMap(clip, recording, screenshot);
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true,
    UseStringEnumConverter = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true)]
[JsonSerializable(typeof(Settings))]
internal sealed partial class SettingsJson : JsonSerializerContext;

public sealed class SettingsStore
{
    private readonly string _path;
    private readonly Lock _gate = new();
    private Settings _current;

    public SettingsStore(string path)
    {
        _path = path;
        _current = Load(path);
    }

    public event Action<Settings, Settings>? Changed;

    public string FilePath => _path;
    public Settings Current { get { lock (_gate) return _current; } }

    /// <summary>Applique une modification et l'enregistre. Un échec d'écriture n'annule pas le réglage en cours.</summary>
    public void Update(Func<Settings, Settings> change)
    {
        Settings before, after;
        lock (_gate)
        {
            before = _current;
            after = change(before).Normalized();
            if (after == before) return;
            _current = after;
            Save(after);
        }
        Changed?.Invoke(before, after);
    }

    /// <summary>Relit le fichier : l'interface et l'agent sont deux programmes qui le partagent.</summary>
    public void Reload()
    {
        Settings before, after;
        lock (_gate)
        {
            if (!File.Exists(_path)) return;
            before = _current;
            after = _current = Load(_path);
        }
        if (after != before) Changed?.Invoke(before, after);
    }

    /// <summary>Crée le fichier au premier lancement, pour qu'il soit trouvable et modifiable.</summary>
    public void SaveIfMissing()
    {
        lock (_gate)
            if (!File.Exists(_path)) Save(_current);
    }

    private void Save(Settings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            string temporary = _path + ".tmp";
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(settings, SettingsJson.Default.Settings));
            File.Move(temporary, _path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error("réglages", "Enregistrement impossible", e);
        }
    }

    private static Settings Load(string path)
    {
        if (!File.Exists(path)) return new Settings();
        try
        {
            var settings = JsonSerializer.Deserialize(File.ReadAllBytes(path), SettingsJson.Default.Settings);
            return (settings ?? new Settings()).Normalized();
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Warn("réglages", $"Fichier illisible, valeurs par défaut utilisées : {e.Message}");
            try { File.Copy(path, path + ".illisible", overwrite: true); }
            catch (Exception copy) when (copy is IOException or UnauthorizedAccessException) { }
            return new Settings();
        }
    }
}
