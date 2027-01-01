using System.Text.Json;
using System.Text.Json.Serialization;
using Arx.Core.Util;

namespace Arx.Core.Library;

public sealed record Mark(DateTime Utc, string Game);

public sealed class MarkData
{
    /// <summary>Tous les repères récents, qu'un clip les contienne ou non.</summary>
    public List<Mark> Marks { get; init; } = [];

    /// <summary>Pour chaque fichier, l'instant de ses repères en secondes depuis son début.</summary>
    public Dictionary<string, double[]> Files { get; init; } = [];
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(MarkData))]
internal sealed partial class MarkJson : JsonSerializerContext;

/// <summary>Repères posés en jeu. L'agent écrit, l'interface ne fait que lire.</summary>
public sealed class MarkStore(string path)
{
    private const int MaxMarks = 500, MaxFiles = 2000;
    private readonly Lock _gate = new();

    public void Add(DateTime utc, string game) => Change(data =>
    {
        data.Marks.Add(new Mark(utc, game));
        if (data.Marks.Count > MaxMarks) data.Marks.RemoveRange(0, data.Marks.Count - MaxMarks);
        return true;
    });

    /// <summary>Rattache à un nouveau fichier les repères posés pendant qu'il était filmé. Renvoie leur nombre.</summary>
    public int Attach(string key, string game, DateTime startUtc, double seconds)
    {
        int count = 0;
        Change(data =>
        {
            double[] inside = [.. data.Marks.Where(m => m.Game == game).Select(m => (m.Utc - startUtc).TotalSeconds).Where(s => s >= 0 && s <= seconds).Order()];
            count = inside.Length;
            if (count == 0) return false;
            if (data.Files.Count >= MaxFiles) data.Files.Remove(data.Files.Keys.First());
            data.Files[key] = inside;
            return true;
        });
        return count;
    }

    public double[] For(string key)
    {
        lock (_gate) return Load().Files.GetValueOrDefault(key) ?? [];
    }

    private void Change(Func<MarkData, bool> change)
    {
        lock (_gate)
        {
            var data = Load();
            if (!change(data)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temporary = path + ".tmp";
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(data, MarkJson.Default.MarkData));
            File.Move(temporary, path, overwrite: true);
        }
    }

    private MarkData Load()
    {
        if (!File.Exists(path)) return new MarkData();
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllBytes(path), MarkJson.Default.MarkData) ?? new MarkData();
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Warn("repères", $"Fichier illisible : {e.Message}");
            return new MarkData();
        }
    }
}
