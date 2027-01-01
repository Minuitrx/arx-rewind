using System.Globalization;
using System.Text.RegularExpressions;
using Arx.Core.Clips;

namespace Arx.Core.Library;

/// <summary>Un fichier créé par ARX REWIND, reconnu à son nom. Les autres fichiers du dossier sont ignorés.</summary>
public sealed partial record ClipFile
{
    public required string Path { get; init; }
    public required string Game { get; init; }
    public required DateTime Date { get; init; }
    public required CaptureKind Kind { get; init; }
    public required long Bytes { get; init; }
    public required DateTime Modified { get; init; }
    public bool Edited { get; init; }

    public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);

    /// <summary>Clé des favoris et des tags : reste valable si le dossier des clips est déplacé.</summary>
    public string Key => KeyOf(Path);

    public static string KeyOf(string path) => System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(path)) + "/" + System.IO.Path.GetFileName(path);

    [GeneratedRegex(@"^(?<game>.+) (?<date>\d{4}-\d{2}-\d{2} \d{2}-\d{2}-\d{2})(?<rest>( .*)?)$")]
    private static partial Regex Pattern();

    public const string EditedMark = "(montage)";

    public static ClipFile? FromPath(string path)
    {
        string extension = System.IO.Path.GetExtension(path).ToLowerInvariant();
        if (extension is not (".mp4" or ".png")) return null;
        var match = Pattern().Match(System.IO.Path.GetFileNameWithoutExtension(path));
        if (!match.Success || !DateTime.TryParseExact(match.Groups["date"].Value, "yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var date)) return null;
        var info = new FileInfo(path);
        if (!info.Exists) return null;
        string rest = match.Groups["rest"].Value;
        return new ClipFile
        {
            Path = path, Game = match.Groups["game"].Value, Date = date, Bytes = info.Length, Modified = info.LastWriteTimeUtc,
            Kind = extension == ".png" ? CaptureKind.Screenshot : rest.Contains("(enregistrement)") ? CaptureKind.Recording : CaptureKind.Clip,
            Edited = rest.Contains(EditedMark),
        };
    }

    /// <summary>Tous les fichiers d'ARX REWIND rangés dans les dossiers de jeux, du plus récent au plus ancien.</summary>
    public static List<ClipFile> Scan(string root)
    {
        var files = new List<ClipFile>();
        if (!Directory.Exists(root)) return files;
        foreach (string folder in Directory.EnumerateDirectories(root))
        {
            try
            {
                foreach (string path in Directory.EnumerateFiles(folder))
                    if (FromPath(path) is { } file) files.Add(file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Util.Log.Warn("bibliothèque", $"Dossier illisible : {folder} ({e.Message})");
            }
        }
        files.Sort((a, b) => b.Date != a.Date ? b.Date.CompareTo(a.Date) : string.CompareOrdinal(b.Path, a.Path));
        return files;
    }
}
