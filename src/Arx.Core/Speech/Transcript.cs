using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Arx.Core.Library;
using Arx.Core.Replay;
using Arx.Core.Shield;
using Arx.Core.Util;

namespace Arx.Core.Speech;

/// <summary>Un mot entendu, avec sa ponctuation. Instants en secondes dans le fichier.</summary>
public sealed record SpokenWord(string Text, double Start, double End, AudioRole Role);

public sealed record Transcript
{
    public SpokenWord[] Words { get; init; } = [];
}

/// <summary>Réponse d'ArxTexte pour un fichier, sur une seule ligne.</summary>
public sealed record SpeechAnswer
{
    public string Path { get; init; } = "";
    public SpokenWord[]? Words { get; init; }
    public string? Error { get; init; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(Transcript))]
[JsonSerializable(typeof(SpeechAnswer))]
public sealed partial class SpeechJson : JsonSerializerContext;

public static class WordBuilder
{
    private const double LongestToken = 0.4;

    /// <summary>Le moteur rend des syllabes. Une espace au début en commence un nouveau mot.</summary>
    public static List<SpokenWord> FromTokens(IReadOnlyList<string> tokens, IReadOnlyList<float> times, double offset, double limit, AudioRole role)
    {
        var words = new List<SpokenWord>();
        var text = new StringBuilder();
        double start = 0, last = 0;
        void Close(double next)
        {
            string word = text.ToString().Trim();
            text.Clear();
            if (word.Length == 0) return;
            double end = Math.Max(start + 0.05, Math.Min(Math.Min(next, last + LongestToken), limit));
            // « monstre ! » : en français, la ponctuation double suit une espace. Elle reste avec son mot.
            if (words.Count > 0 && !word.Any(char.IsLetterOrDigit)) words[^1] = words[^1] with { Text = $"{words[^1].Text}\u00A0{word}", End = Math.Max(words[^1].End, Math.Min(end, last)) };
            else words.Add(new SpokenWord(word, start, end, role));
        }
        for (int i = 0; i < Math.Min(tokens.Count, times.Count); i++)
        {
            double time = offset + times[i];
            if (tokens[i].StartsWith(' ') || tokens[i].StartsWith('▁') || text.Length == 0)
            {
                Close(time);
                start = time;
            }
            text.Append(tokens[i].Replace('▁', ' '));
            last = time;
        }
        Close(limit);
        return words;
    }
}

/// <summary>Une transcription par clip, dans son propre petit fichier. Seule l'interface les écrit.</summary>
public sealed class TranscriptStore(string folder)
{
    private readonly Dictionary<string, Transcript?> _known = [];

    private string PathOf(string key) => Path.Combine(folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..24] + ".json");

    public Transcript? Get(string key)
    {
        if (_known.TryGetValue(key, out var known)) return known;
        Transcript? read = null;
        string path = PathOf(key);
        try
        {
            if (File.Exists(path)) read = JsonSerializer.Deserialize(File.ReadAllBytes(path), SpeechJson.Default.Transcript);
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            // Illisible : le clip sera simplement transcrit de nouveau.
            Log.Warn("parole", $"Transcription illisible : {path} ({e.Message})");
        }
        return _known[key] = read;
    }

    public void Save(string key, Transcript transcript)
    {
        Directory.CreateDirectory(folder);
        string path = PathOf(key), temporary = path + ".tmp";
        File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(transcript, SpeechJson.Default.Transcript));
        File.Move(temporary, path, overwrite: true);
        _known[key] = transcript;
    }

    public void Forget(string key)
    {
        _known.Remove(key);
        try { File.Delete(PathOf(key)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("parole", $"Transcription non supprimée : {e.Message}"); }
    }

    /// <summary>Un clip supprimé ne laisse pas ses paroles derrière lui.</summary>
    public void Keep(IEnumerable<string> keys)
    {
        if (!Directory.Exists(folder)) return;
        var kept = keys.Select(PathOf).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (string path in Directory.EnumerateFiles(folder, "*.json"))
        {
            if (kept.Contains(path)) continue;
            try { File.Delete(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("parole", $"Transcription non supprimée : {e.Message}"); }
        }
    }

    public void Clear()
    {
        _known.Clear();
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }
}

/// <summary>Un passage trouvé, avec quelques mots autour pour le reconnaître.</summary>
public sealed record SpokenMatch(double Start, double End, string Quote, AudioRole Role);

/// <summary>Cherche une phrase dans ce qui a été dit, sans tenir compte des accents, des majuscules ni d'une petite faute.</summary>
public static class SpeechSearch
{
    private readonly record struct Piece(string Text, int Word);

    public static List<SpokenMatch> Find(Transcript transcript, string query)
    {
        var wanted = Pieces([query]);
        // Une ou deux lettres se trouvent partout : autant ne rien montrer.
        if (wanted.Count == 0 || wanted.Sum(p => p.Text.Length) < 3) return [];
        var found = new List<SpokenMatch>();
        foreach (var speaker in transcript.Words.GroupBy(w => w.Role))
        {
            var words = speaker.OrderBy(w => w.Start).ToArray();
            var pieces = Pieces(words.Select(w => w.Text));
            for (int i = 0; i + wanted.Count <= pieces.Count; i++)
            {
                bool all = true;
                for (int j = 0; j < wanted.Count && all; j++) all = Same(pieces[i + j].Text, wanted[j].Text, typing: j == wanted.Count - 1);
                if (!all) continue;
                int first = pieces[i].Word, last = pieces[i + wanted.Count - 1].Word;
                found.Add(new SpokenMatch(words[first].Start, words[last].End, Quote(words, first, last), speaker.Key));
                i += wanted.Count - 1;
            }
        }
        return [.. found.OrderBy(f => f.Start)];
    }

    private static List<Piece> Pieces(IEnumerable<string> words)
    {
        var pieces = new List<Piece>();
        int index = 0;
        var text = new StringBuilder();
        foreach (string word in words)
        {
            // « t'es » et « passe-moi » comptent pour deux mots : on peut taper l'un ou l'autre.
            foreach (char c in ClipSearch.Simplify(word) + " ")
            {
                if (char.IsLetterOrDigit(c)) text.Append(c);
                else if (text.Length > 0)
                {
                    pieces.Add(new Piece(text.ToString(), index));
                    text.Clear();
                }
            }
            index++;
        }
        return pieces;
    }

    private static bool Same(string said, string wanted, bool typing) =>
        said == wanted || typing && wanted.Length >= 2 && said.StartsWith(wanted, StringComparison.Ordinal) || wanted.Length >= 5 && SensitiveText.Distance(said, wanted, 1) <= 1;

    private static string Quote(SpokenWord[] words, int first, int last)
    {
        int from = first, to = last;
        static bool Ends(SpokenWord word) => word.Text[^1] is '.' or '!' or '?' or '…';
        while (from > 0 && first - from < 3 && !Ends(words[from - 1]) && words[from].Start - words[from - 1].End < 1) from--;
        while (to < words.Length - 1 && to - last < 4 && !Ends(words[to]) && words[to + 1].Start - words[to].End < 1) to++;
        return string.Join(' ', words[from..(to + 1)].Select(w => w.Text));
    }
}
