using System.Text.Json;
using System.Text.Json.Serialization;
using Arx.Core.Clips;
using Arx.Core.Util;

namespace Arx.Core.Library;

public sealed record ClipNotes
{
    public bool Favorite { get; init; }
    public string[] Tags { get; init; } = [];
    public string? Title { get; init; }

    [JsonIgnore] public bool IsEmpty => !Favorite && Tags.Length == 0 && string.IsNullOrEmpty(Title);
}

public sealed class LibraryData
{
    public Dictionary<string, ClipNotes> Clips { get; init; } = [];
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(LibraryData))]
internal sealed partial class LibraryJson : JsonSerializerContext;

/// <summary>Favoris, tags et titres. L'interface écrit, l'agent ne fait que lire avant une purge.</summary>
public sealed class LibraryStore(string path)
{
    private readonly Lock _gate = new();
    private LibraryData _data = new();

    /// <summary>Faux si le fichier existe mais n'a pas pu être lu : on ignore alors quels clips sont favoris.</summary>
    public bool IsReliable { get; private set; } = true;

    public LibraryStore Load()
    {
        lock (_gate)
        {
            IsReliable = true;
            if (!File.Exists(path)) { _data = new LibraryData(); return this; }
            try
            {
                _data = JsonSerializer.Deserialize(File.ReadAllBytes(path), LibraryJson.Default.LibraryData) ?? throw new JsonException("Fichier vide");
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
            {
                IsReliable = false;
                Log.Warn("bibliothèque", $"Favoris et tags illisibles : {e.Message}");
            }
            return this;
        }
    }

    public ClipNotes Get(string key)
    {
        lock (_gate) return _data.Clips.GetValueOrDefault(key) ?? new ClipNotes();
    }

    public void Set(string key, ClipNotes notes)
    {
        lock (_gate)
        {
            if (notes.IsEmpty) _data.Clips.Remove(key);
            else _data.Clips[key] = notes;
            Save();
        }
    }

    public void Forget(string key) => Set(key, new ClipNotes());

    public string[] AllTags()
    {
        lock (_gate)
            return [.. _data.Clips.Values.SelectMany(c => c.Tags).GroupBy(t => t, StringComparer.CurrentCultureIgnoreCase).OrderByDescending(g => g.Count()).Select(g => g.First())];
    }

    private void Save()
    {
        if (!IsReliable && File.Exists(path)) File.Copy(path, path + ".illisible", overwrite: true);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + ".tmp";
        File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(_data, LibraryJson.Default.LibraryData));
        File.Move(temporary, path, overwrite: true);
        IsReliable = true;
    }

    public static string[] ParseTags(string text) =>
        [.. text.Split([',', ';', '#', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.CurrentCultureIgnoreCase)];
}

public sealed record PurgeResult(int Deleted, long FreedBytes, bool OverLimit);

/// <summary>
/// Respecte la limite d'espace en supprimant les clips les plus anciens. Jamais un favori, un montage,
/// une capture d'écran, un clip de moins d'une heure, ni un fichier qu'ARX REWIND n'a pas créé.
/// </summary>
public static class StoragePurge
{
    private static readonly TimeSpan MinimumAge = TimeSpan.FromHours(1);

    public static PurgeResult Run(string root, LibraryStore library, long limitBytes, DateTime utcNow)
    {
        if (limitBytes <= 0) return new PurgeResult(0, 0, false);
        var files = ClipFile.Scan(root);
        long total = files.Sum(f => f.Bytes);
        if (total <= limitBytes) return new PurgeResult(0, 0, false);
        library.Load();
        if (!library.IsReliable)
        {
            Log.Warn("purge", "Annulée : la liste des favoris est illisible.");
            return new PurgeResult(0, 0, true);
        }

        int deleted = 0;
        long freed = 0;
        foreach (var file in Enumerable.Reverse(files))
        {
            if (total <= limitBytes) break;
            if (file.Edited || file.Kind == CaptureKind.Screenshot || utcNow - file.Modified < MinimumAge || library.Get(file.Key).Favorite) continue;
            try
            {
                File.Delete(file.Path);
                total -= file.Bytes;
                freed += file.Bytes;
                deleted++;
                Log.Info("purge", $"Supprimé : {file.Path} ({file.Bytes / 1048576.0:0} Mo)");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Warn("purge", $"Suppression impossible : {file.Path} ({e.Message})");
            }
        }
        return new PurgeResult(deleted, freed, total > limitBytes);
    }
}

/// <summary>Recherche dans la bibliothèque : tous les mots doivent être présents, sans tenir compte des accents.</summary>
public static class ClipSearch
{
    public static bool Matches(ClipFile file, ClipNotes notes, string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        string text = Simplify($"{file.Name} {file.Game} {notes.Title} {string.Join(' ', notes.Tags)} {file.Date:yyyy-MM-dd dd/MM/yyyy}");
        return Simplify(query).Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word => text.Contains(word.TrimStart('#'), StringComparison.Ordinal));
    }

    public static string Simplify(string text)
    {
        var result = new System.Text.StringBuilder(text.Length);
        foreach (char c in text.ToLowerInvariant()) result.Append(Fold(c));
        return result.ToString();
    }

    // L'application n'embarque pas les tables Unicode complètes : ces lettres couvrent le français et ses voisins.
    private static char Fold(char c) => c switch
    {
        'à' or 'â' or 'ä' or 'á' or 'ã' or 'å' => 'a',
        'é' or 'è' or 'ê' or 'ë' => 'e',
        'î' or 'ï' or 'í' or 'ì' => 'i',
        'ô' or 'ö' or 'ó' or 'ò' or 'õ' => 'o',
        'ù' or 'û' or 'ü' or 'ú' => 'u',
        'ç' => 'c',
        'ñ' => 'n',
        'ÿ' or 'ý' => 'y',
        _ => c,
    };
}
