namespace Arx.Core.Speech;

/// <summary>Corrections à la main : le texte change, les instants restent.</summary>
public static class TranscriptEdit
{
    /// <summary>Des phrases courtes, d'une seule personne chacune.</summary>
    public static List<SpokenWord[]> Phrases(Transcript transcript)
    {
        var phrases = new List<SpokenWord[]>();
        foreach (var speaker in transcript.Words.GroupBy(w => w.Role))
        {
            var current = new List<SpokenWord>();
            foreach (var word in speaker.OrderBy(w => w.Start))
            {
                if (current.Count > 0 && (current[^1].Text[^1] is '.' or '!' or '?' or '…' || word.Start - current[^1].End > 0.8 || current.Count >= 14))
                {
                    phrases.Add([.. current]);
                    current.Clear();
                }
                current.Add(word);
            }
            if (current.Count > 0) phrases.Add([.. current]);
        }
        return [.. phrases.OrderBy(p => p[0].Start)];
    }

    /// <summary>Même nombre de mots : chacun garde son instant. Sinon la durée est partagée selon la longueur des mots.</summary>
    public static SpokenWord[] Replace(SpokenWord[] phrase, string text)
    {
        string[] words = text.Split((char[])[' ', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 || phrase.Length == 0) return [];
        if (words.Length == phrase.Length) return [.. phrase.Select((w, i) => w with { Text = words[i] })];
        double start = phrase[0].Start, length = phrase[^1].End - start, total = words.Sum(w => w.Length + 1), done = 0;
        var result = new SpokenWord[words.Length];
        for (int i = 0; i < words.Length; i++)
        {
            double from = start + length * done / total;
            done += words[i].Length + 1;
            result[i] = new SpokenWord(words[i], from, start + length * done / total, phrase[0].Role);
        }
        return result;
    }
}
