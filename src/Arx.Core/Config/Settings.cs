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
            ClipHotkey = Hotkey.TryParse(ClipHotkey, out _) ? ClipHotkey : defaults.ClipHotkey,
            RecordingHotkey = Hotkey.TryParse(RecordingHotkey, out _) ? RecordingHotkey : defaults.RecordingHotkey,
            ScreenshotHotkey = Hotkey.TryParse(ScreenshotHotkey, out _) ? ScreenshotHotkey : defaults.ScreenshotHotkey,
            ClipsFolder = string.IsNullOrWhiteSpace(ClipsFolder) ? null : ClipsFolder.Trim(),
            CustomGames = [.. (CustomGames ?? []).Where(g => !string.IsNullOrWhiteSpace(g?.Exe) && !string.IsNullOrWhiteSpace(g.Name))],
            IgnoredGames = [.. (IgnoredGames ?? []).Where(e => !string.IsNullOrWhiteSpace(e))],
        };
    }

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
