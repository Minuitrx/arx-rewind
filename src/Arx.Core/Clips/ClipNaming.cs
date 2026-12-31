using System.Globalization;
using System.Text;

namespace Arx.Core.Clips;

public enum CaptureKind { Clip, Recording, Screenshot }

/// <summary>Noms de dossiers et de fichiers lisibles, valides sous Windows et jamais écrasés.</summary>
public static class ClipNaming
{
    private const int MaxNameLength = 80;
    private const string Forbidden = "<>:\"/\\|?*";

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    public static string Sanitize(string name, string fallback = "Jeu")
    {
        var result = new StringBuilder(name.Length);
        foreach (char c in name)
        {
            if (c is '™' or '®' or '©') continue;
            result.Append(c < 32 || Forbidden.Contains(c) ? ' ' : c);
        }
        string clean = string.Join(' ', result.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (clean.Length > MaxNameLength) clean = clean[..MaxNameLength];
        clean = clean.Trim(' ', '.');
        if (clean.Length == 0) return fallback;
        int dot = clean.IndexOf('.');
        return Reserved.Contains(dot < 0 ? clean : clean[..dot]) ? "_" + clean : clean;
    }

    public static string FolderFor(string root, string game) => Path.Combine(root, Sanitize(game));

    /// <summary>Nom d'un montage, rangé à côté du clip d'origine.</summary>
    public static string BuildEditedPath(string folder, string game, DateTime date)
    {
        string name = $"{Sanitize(game)} {date.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture)} {Library.ClipFile.EditedMark}";
        string path = Path.Combine(folder, name + ".mp4");
        for (int i = 2; File.Exists(path); i++) path = Path.Combine(folder, $"{name} {i}.mp4");
        return path;
    }

    public static string BuildPath(string root, string game, DateTime localTime, CaptureKind kind, int part = 1, int parts = 1)
    {
        string suffix = kind == CaptureKind.Recording ? " (enregistrement)" : "";
        if (parts > 1) suffix += $" ({part} sur {parts})";
        string extension = kind == CaptureKind.Screenshot ? ".png" : ".mp4";
        string name = Sanitize(game) + " " + localTime.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture) + suffix;
        string folder = FolderFor(root, game);

        string path = Path.Combine(folder, name + extension);
        for (int i = 2; File.Exists(path); i++) path = Path.Combine(folder, $"{name} {i}{extension}");
        return path;
    }
}
