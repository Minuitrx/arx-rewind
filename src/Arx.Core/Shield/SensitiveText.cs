using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace Arx.Core.Shield;

/// <summary>Rectangle dans l'image, de 0 à 1 : il ne dépend pas de la résolution.</summary>
public readonly record struct Box(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public double Area => Math.Max(0, Width) * Math.Max(0, Height);

    public Box Union(Box other)
    {
        double x = Math.Min(X, other.X), y = Math.Min(Y, other.Y);
        return new Box(x, y, Math.Max(Right, other.Right) - x, Math.Max(Bottom, other.Bottom) - y);
    }

    public Box Intersect(Box other)
    {
        double x = Math.Max(X, other.X), y = Math.Max(Y, other.Y);
        return new Box(x, y, Math.Max(0, Math.Min(Right, other.Right) - x), Math.Max(0, Math.Min(Bottom, other.Bottom) - y));
    }

    /// <summary>Part commune : 1 si les deux rectangles sont identiques, 0 s'ils ne se touchent pas.</summary>
    public double Overlap(Box other) => Area + other.Area > 0 ? Intersect(other).Area / (Area + other.Area - Intersect(other).Area) : 0;

    public Box Grow(double x, double y) => new Box(X - x, Y - y, Width + 2 * x, Height + 2 * y).Intersect(new Box(0, 0, 1, 1));
}

public readonly record struct TextWord(string Text, Box Box);

/// <summary>Une ligne lue dans une image, mot par mot.</summary>
public sealed record TextLine(IReadOnlyList<TextWord> Words);

public enum SecretKind { Email, IpAddress, Name, Notification, Manual }

public sealed record Secret(SecretKind Kind, string Text, Box Box);

/// <summary>
/// Repère dans un texte lu à l'écran ce qu'on ne veut pas partager. La lecture d'image se trompe
/// souvent (« © » pour « @ », « , » pour « . ») : mieux vaut proposer une zone de trop qu'en rater une.
/// </summary>
public static partial class SensitiveText
{
    [GeneratedRegex(@"[\p{L}\d._%+\-]{1,64}\s?(?:@|©|®|\(a\)|\(at\)|\[at\])\s?[\p{L}\d\-]{1,40}(?:\s?\.\s?\p{L}{2,24}|\s?,\s?(?:com|fr|net|org|eu|io|gg|me|be|ch|ca)\b)+", RegexOptions.IgnoreCase)]
    private static partial Regex Email();

    // L'arobase a disparu à la lecture, mais le fournisseur trahit l'adresse.
    [GeneratedRegex(@"[\p{L}\d._%+\-]{2,64}\s?(?:gmail|googlemail|hotmail|outlook|yahoo|icloud|live|msn|proton|protonmail|orange|wanadoo|laposte|sfr|free|bbox)\s?[.,]\s?(?:com|fr|net|org|me|be|ch|ca)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ProviderEmail();

    [GeneratedRegex(@"(?<![\d.,])(\d{1,3})\s?([.,])\s?(\d{1,3})\s?([.,])\s?(\d{1,3})\s?([.,])\s?(\d{1,3})(?![.,]?\d)")]
    private static partial Regex IpV4();

    [GeneratedRegex(@"(?<![\w:])[0-9a-f:]{6,45}(?![\w:])", RegexOptions.IgnoreCase)]
    private static partial Regex IpV6();

    [GeneratedRegex(@"(?:\bv|\bver|version|build|patch)\s?[.:]?\s?$", RegexOptions.IgnoreCase)]
    private static partial Regex VersionBefore();

    public static List<Secret> Find(IReadOnlyList<TextLine> lines, IReadOnlyList<string> names)
    {
        var found = new List<Secret>();
        foreach (var line in lines)
        {
            if (line.Words.Count == 0) continue;
            var text = new StringBuilder();
            var starts = new int[line.Words.Count];
            for (int i = 0; i < line.Words.Count; i++)
            {
                if (i > 0) text.Append(' ');
                starts[i] = text.Length;
                text.Append(line.Words[i].Text);
            }
            string full = text.ToString();

            void Add(SecretKind kind, int from, int length)
            {
                Box? box = null;
                for (int i = 0; i < starts.Length; i++)
                    if (starts[i] < from + length && starts[i] + line.Words[i].Text.Length > from) box = box?.Union(line.Words[i].Box) ?? line.Words[i].Box;
                if (box is { } area && !found.Any(f => f.Kind == kind && f.Box.Overlap(area) > 0.8)) found.Add(new Secret(kind, full.Substring(from, length).Trim(), area));
            }

            foreach (Match match in Email().Matches(full)) Add(SecretKind.Email, match.Index, match.Length);
            foreach (Match match in ProviderEmail().Matches(full)) Add(SecretKind.Email, match.Index, match.Length);
            foreach (Match match in IpV4().Matches(full))
                if (IsIpV4(match) && !VersionBefore().IsMatch(full[..match.Index])) Add(SecretKind.IpAddress, match.Index, match.Length);
            foreach (Match match in IpV6().Matches(full))
                if (IsIpV6(match.Value)) Add(SecretKind.IpAddress, match.Index, match.Length);
            foreach (string name in names) FindName(line, starts, name, Add);

            if (IsDiscordTitle(line, full)) found.Add(new Secret(SecretKind.Notification, "Discord", NotificationArea(line)));
        }
        return found;
    }

    private static bool IsIpV4(Match match)
    {
        int commas = 0;
        foreach (int group in new[] { 2, 4, 6 }) if (match.Groups[group].Value == ",") commas++;
        return commas <= 1 && new[] { 1, 3, 5, 7 }.All(g => int.Parse(match.Groups[g].Value, CultureInfo.InvariantCulture) <= 255);
    }

    // « 12:34:56 » est une heure : il faut au moins quatre groupes, ou l'abréviation « :: ».
    private static bool IsIpV6(string text) =>
        (text.Count(c => c == ':') >= 4 || text.Contains("::")) && text.Any(char.IsAsciiHexDigit) && IPAddress.TryParse(text, out var address) && address.AddressFamily == AddressFamily.InterNetworkV6;

    // Pseudos

    private static void FindName(TextLine line, int[] starts, string name, Action<SecretKind, int, int> add)
    {
        string wanted = Simplify(name);
        if (wanted.Length < 3) return;
        int tolerance = wanted.Length >= 9 ? 2 : wanted.Length >= 5 ? 1 : 0;
        int most = Math.Min(line.Words.Count, name.Count(c => c == ' ') + 2);
        for (int first = 0; first < line.Words.Count; first++)
        {
            string joined = "";
            for (int count = 1; count <= most && first + count <= line.Words.Count; count++)
            {
                joined += Simplify(line.Words[first + count - 1].Text);
                if (joined.Length < wanted.Length - tolerance) continue;
                // Collé à un tag de clan ou à un score, le pseudo reste reconnaissable.
                if (joined.Contains(wanted, StringComparison.Ordinal) && (wanted.Length >= 4 || joined.Length == wanted.Length) || Distance(joined, wanted, tolerance) <= tolerance)
                {
                    int end = first + count - 1;
                    add(SecretKind.Name, starts[first], starts[end] + line.Words[end].Text.Length - starts[first]);
                }
                break;
            }
        }
    }

    /// <summary>Une seule forme pour les caractères que la lecture confond : I, l, 1 et i, O et 0…</summary>
    internal static string Simplify(string text)
    {
        var simple = new StringBuilder(text.Length);
        foreach (char c in text.ToLowerInvariant())
        {
            char kept = c switch
            {
                '0' => 'o', '1' or 'i' or '|' or '!' or 'í' or 'ì' or 'î' or 'ï' => 'l', '5' or '$' => 's', '8' => 'b', '2' => 'z',
                'é' or 'è' or 'ê' or 'ë' => 'e', 'à' or 'â' or 'ä' => 'a', 'ç' => 'c', 'ô' or 'ö' => 'o', 'ù' or 'û' or 'ü' => 'u', _ => c,
            };
            if (char.IsLetterOrDigit(kept)) simple.Append(kept);
        }
        return simple.ToString();
    }

    internal static int Distance(string a, string b, int limit)
    {
        if (Math.Abs(a.Length - b.Length) > limit) return limit + 1;
        var row = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) row[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            int diagonal = row[0];
            row[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = Math.Min(Math.Min(row[j], row[j - 1]) + 1, diagonal + (a[i - 1] == b[j - 1] ? 0 : 1));
                diagonal = row[j];
                row[j] = cost;
            }
        }
        return row[b.Length];
    }

    // Notification Windows de Discord : une carte en bas à droite, avec le nom de l'application en titre.

    private static bool IsDiscordTitle(TextLine line, string full) =>
        line.Words[0].Box is { X: > 0.6, Y: > 0.45 } && line.Words.Count <= 3 && full.Length <= 12 && Simplify(full).Contains(Simplify("discord"), StringComparison.Ordinal);

    private static Box NotificationArea(TextLine line)
    {
        var title = line.Words[0].Box;
        double left = Math.Max(0, title.X - 0.03), top = Math.Max(0, title.Y - 0.02);
        return new Box(left, top, 1 - left, 1 - top);
    }
}
