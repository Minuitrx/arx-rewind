using System.Text;
using Arx.Core.Config;

namespace Arx.Core.Voice;

/// <summary>Un mot entendu, avec sa place dans le flux du micro, en secondes.</summary>
public readonly record struct HeardWord(string Text, double Start, double End);

/// <param name="Start">Début de la phrase : l'action à garder s'est passée avant.</param>
public readonly record struct HeardCommand(VoiceCommand Command, double Start, string Text);

/// <summary>
/// Les phrases comprises dans une langue. Le moteur ne connaît pas le mot « Arx » : il l'entend comme
/// « arc », « arte » ou « arcs », et ces voisins en tiennent lieu.
/// </summary>
public sealed class VoicePhrases
{
    /// <summary>Mot que le moteur rend pour tout ce qui n'est pas dans la liste.</summary>
    public const string Unknown = "[unk]";

    /// <summary>Silence exigé avant la commande si quelque chose la précède.</summary>
    public const double PauseBefore = 0.3;

    private static readonly string[] FrenchWake = ["arc", "arcs", "arf", "arte", "ark", "axe"];
    private static readonly string[] EnglishWake = ["arcs", "arks", "ark", "arc", "marx", "parks"];

    private static readonly (string Word, int Value)[] FrenchNumbers =
        [("deux", 2), ("trois", 3), ("quatre", 4), ("cinq", 5), ("dix", 10), ("quinze", 15), ("vingt", 20), ("trente", 30), ("quarante", 40), ("soixante", 60)];
    private static readonly (string Word, int Value)[] EnglishNumbers =
        [("two", 2), ("three", 3), ("four", 4), ("five", 5), ("ten", 10), ("fifteen", 15), ("twenty", 20), ("thirty", 30), ("forty", 40), ("sixty", 60)];

    // Des phrases ordinaires proches des commandes : sans elles, le moteur rabat tout sur une commande.
    private static readonly string[] FrenchDecoys =
    [
        "max marque la", "vas-y clique ça", "marque la", "clip ça c'était", "un clip", "mon clip", "son clip", "ce clip", "il a", "c'est", "ça", "je", "tu", "on",
        "le", "la", "les", "des", "un", "une", "de", "et", "à", "pas", "que", "qui", "dans", "sur", "alors", "oui", "non", "mais", "attention", "marc", "clique",
        "slip", "quitte", "art", "arrête", "alex", "ares",
    ];
    private static readonly string[] EnglishDecoys =
    [
        "mark that", "mark the", "click that", "clip that was", "delete the", "a clip", "my clip", "his clip", "the clip", "it was", "that", "i", "you", "he", "we",
        "the", "a", "and", "to", "of", "in", "on", "it", "is", "not", "what", "yes", "no", "but", "so", "alex", "max", "art", "park", "dark", "are", "could", "quick", "look",
    ];

    private readonly Dictionary<string, VoiceCommand> _commands = new(StringComparer.Ordinal);
    private readonly string[] _wake, _decoys;
    private readonly int _longest;

    public VoicePhrases(bool french, IEnumerable<string> customClips)
    {
        _wake = french ? FrenchWake : EnglishWake;
        _decoys = french ? FrenchDecoys : EnglishDecoys;
        if (french)
        {
            Add("clip ça", VoiceAction.Clip);
            Add("clip la dernière minute", VoiceAction.Clip, 60);
            foreach (var (word, value) in FrenchNumbers)
            {
                Add($"clip les {word} dernières secondes", VoiceAction.Clip, value);
                Add($"clip les {word} dernières minutes", VoiceAction.Clip, value * 60);
            }
            Add("marque", VoiceAction.Mark);
            Add("supprime le dernier", VoiceAction.DeleteLast);
            Add("oui", VoiceAction.Yes);
            Add("non", VoiceAction.No);
        }
        else
        {
            Add("clip that", VoiceAction.Clip);
            Add("clip the last minute", VoiceAction.Clip, 60);
            foreach (var (word, value) in EnglishNumbers)
            {
                Add($"clip the last {word} seconds", VoiceAction.Clip, value);
                Add($"clip the last {word} minutes", VoiceAction.Clip, value * 60);
            }
            Add("mark", VoiceAction.Mark);
            Add("delete the last one", VoiceAction.DeleteLast);
            Add("yes", VoiceAction.Yes);
            Add("no", VoiceAction.No);
        }
        Custom = [.. Normalize(customClips)];
        foreach (string phrase in Custom) _commands.TryAdd(phrase, new VoiceCommand(VoiceAction.Clip));
        _longest = _commands.Keys.Max(k => k.Count(c => c == ' ') + 1);
    }

    /// <summary>Phrases ajoutées par l'utilisateur, sans le mot « Arx ».</summary>
    public string[] Custom { get; }

    private void Add(string phrase, VoiceAction action, int seconds = 0)
    {
        // Le tampon ne dépasse pas dix minutes : inutile d'écouter « les quarante dernières minutes ».
        if (seconds <= Settings.MaxBufferSeconds) _commands[phrase] = new VoiceCommand(action, seconds);
    }

    /// <summary>« Arx, Garde ça ! » devient « garde ça ». Les doublons et les phrases vides disparaissent.</summary>
    public static IEnumerable<string> Normalize(IEnumerable<string> phrases)
    {
        foreach (string phrase in phrases.Select(Clean).Where(p => p.Length > 0).Distinct(StringComparer.Ordinal)) yield return phrase;
    }

    private static string Clean(string phrase)
    {
        var letters = new StringBuilder(phrase.Length);
        foreach (char c in phrase.ToLowerInvariant().Replace('’', '\'')) letters.Append(char.IsLetter(c) || c is '\'' or '-' ? c : ' ');
        var words = letters.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).AsEnumerable();
        if (words.FirstOrDefault() == "arx") words = words.Skip(1);
        return string.Join(' ', words.Take(8));
    }

    /// <summary>Liste fermée donnée au moteur, en JSON.</summary>
    public string Grammar()
    {
        var phrases = _wake.SelectMany(w => _commands.Keys.Select(c => $"{w} {c}")).Concat(_decoys).Append(Unknown);
        return "[" + string.Join(",", phrases.Select(p => $"\"{p}\"")) + "]";
    }

    /// <summary>
    /// Cherche une commande dans une phrase terminée. Elle doit en être la fin, et une pause doit la
    /// séparer de ce qui précède : « Sérieux, clip ça, c'était énorme » ne déclenche rien.
    /// </summary>
    public HeardCommand? Find(IReadOnlyList<HeardWord> words)
    {
        int end = words.Count;
        for (int start = Math.Max(0, end - _longest - 1); start < end - 1; start++)
        {
            if (!_wake.Contains(words[start].Text)) continue;
            if (start > 0 && words[start].Start - words[start - 1].End < PauseBefore) continue;
            string phrase = string.Join(' ', words.Skip(start + 1).Select(w => w.Text));
            if (_commands.TryGetValue(phrase, out var command)) return new HeardCommand(command, words[start].Start, $"{words[start].Text} {phrase}");
        }
        return null;
    }
}
