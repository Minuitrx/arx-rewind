using System.Text.Json;
using System.Text.Json.Serialization;
using Arx.Core.Replay;
using Arx.Core.Util;

namespace Arx.Core.Clips;

/// <summary>Trace sur disque d'une sauvegarde demandée mais pas encore terminée.</summary>
public sealed record PendingClip
{
    public required Guid Id { get; init; }
    public required string Game { get; init; }
    public required long StartTicks { get; init; }
    public required long EndTicks { get; init; }
    public required string[] Segments { get; init; }

    /// <summary>Nombre de reprises déjà tentées.</summary>
    public int Attempts { get; init; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(PendingClip))]
internal sealed partial class ClipJson : JsonSerializerContext;

/// <summary>
/// Journal des sauvegardes en attente. Si l'agent s'arrête brutalement pendant l'écriture d'un clip,
/// la demande et ses segments survivent et la sauvegarde reprend au lancement suivant.
/// </summary>
public sealed class ClipJournal
{
    private readonly string _directory;

    public ClipJournal(string directory)
    {
        _directory = directory;
        Directory.CreateDirectory(directory);
    }

    private string PathOf(Guid id) => Path.Combine(_directory, $"{id:N}.json");

    public void Write(PendingClip clip)
    {
        string temporary = PathOf(clip.Id) + ".tmp";
        File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(clip, ClipJson.Default.PendingClip));
        File.Move(temporary, PathOf(clip.Id), overwrite: true);
    }

    public void Complete(Guid id) => File.Delete(PathOf(id));

    public IReadOnlyList<PendingClip> ReadAll()
    {
        var result = new List<PendingClip>();
        foreach (string file in Directory.EnumerateFiles(_directory, "*.json"))
        {
            try
            {
                if (JsonSerializer.Deserialize(File.ReadAllBytes(file), ClipJson.Default.PendingClip) is { } clip)
                    result.Add(clip);
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
            {
                Log.Warn("clip", $"Demande en attente illisible, ignorée : {Path.GetFileName(file)} ({e.Message})");
                try { File.Delete(file); } catch (IOException) { }
            }
        }
        return result;
    }

    /// <summary>Rouvre les segments d'une demande interrompue. Ceux qui manquent sont ignorés.</summary>
    public static ReplayLease OpenSegments(PendingClip clip)
    {
        var slices = new List<ReplaySlice>();
        List<Segment>? group = null;
        foreach (string path in clip.Segments)
        {
            try
            {
                var segment = DiskSegmentStorage.OpenExisting(path);
                if (segment.IsEmpty)
                {
                    segment.RemoveReference();
                    continue;
                }
                if (group is null || group[0].Epoch.Id != segment.Epoch.Id)
                {
                    group = [];
                    slices.Add(new ReplaySlice(segment.Epoch, group));
                }
                group.Add(segment);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
            {
                Log.Warn("clip", $"Segment perdu : {Path.GetFileName(path)} ({e.Message})");
            }
        }
        return new ReplayLease(slices);
    }
}
