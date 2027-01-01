using System.Globalization;
using System.Text;
using Arx.Core.Replay;
using Arx.Core.Speech;

namespace Arx.Core.Editing;

/// <summary>
/// Sous-titres animés : la phrase s'affiche, et chaque mot passe à l'orange quand il est dit.
/// Format ASS, dessiné par libass dans le même graphe FFmpeg que l'aperçu et l'export.
/// </summary>
public static class SubtitleScript
{
    private const string Ink = "&HEAEFF2&", Accent = "&H1F5AFF&", Later = "&H8A&", Now = "&H00&";

    internal sealed record Line(IReadOnlyList<SpokenWord> Words, double End);

    /// <summary>Les mots gardés par le montage, replacés à leur nouvelle heure.</summary>
    internal static List<SpokenWord> Retime(EditProject project)
    {
        var words = new List<SpokenWord>();
        double at = 0;
        foreach (var part in project.Parts)
        {
            double Place(double time) => at + (Math.Clamp(time, part.In, part.Out) - part.In) / part.Speed;
            words.AddRange(part.ActiveWords.Select(w => w with { Start = Place(w.Start), End = Place(w.End) }));
            at += part.Seconds;
        }
        return words;
    }

    internal static List<Line> Lines(IEnumerable<SpokenWord> words, int longest)
    {
        var lines = new List<Line>();
        foreach (var speaker in words.GroupBy(w => w.Role))
        {
            var current = new List<SpokenWord>();
            int length = 0;
            void Close(double next)
            {
                if (current.Count > 0) lines.Add(new Line([.. current], Math.Min(next, current[^1].End + 0.6)));
                current.Clear();
                length = 0;
            }
            foreach (var word in speaker.OrderBy(w => w.Start))
            {
                bool sentence = current.Count > 0 && current[^1].Text[^1] is '.' or '!' or '?' or '…';
                if (current.Count > 0 && (sentence || length + 1 + word.Text.Length > longest || word.Start - current[^1].End > 0.8)) Close(word.Start);
                current.Add(word);
                length += word.Text.Length + 1;
            }
            Close(double.MaxValue);
        }
        return [.. lines.OrderBy(l => l.Words[0].Start)];
    }

    public static string Build(EditProject project, int width, int height, double from)
    {
        bool tall = height > width;
        int size = (int)Math.Round(tall ? width * 0.074 : height * 0.056), side = (int)(width * 0.06);
        // Plus haut s'il y a déjà un texte en bas, et au-dessus des boutons des applications en 9:16.
        double bottom = (tall ? 0.24 : 0.1) + (project.Overlays.Count > 0 ? 0.1 : 0);
        var words = Retime(project);
        bool both = words.Select(w => w.Role).Distinct().Count() > 1;
        var script = new StringBuilder();
        script.Append(CultureInfo.InvariantCulture, $"""
            [Script Info]
            ScriptType: v4.00+
            PlayResX: {width}
            PlayResY: {height}
            WrapStyle: 0
            ScaledBorderAndShadow: yes

            [V4+ Styles]
            Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding

            """);
        foreach (var role in new[] { AudioRole.Microphone, AudioRole.Chat })
        {
            // Deux voix en même temps : chacune garde sa hauteur, rien ne saute.
            int margin = (int)(height * bottom) + (both && role == AudioRole.Chat ? (int)(size * 1.5) : 0);
            script.Append(CultureInfo.InvariantCulture, $"Style: {role},Inter,{size},&H00EAEFF2,&H00EAEFF2,&H00000000,&H00000000,-1,0,0,0,100,100,0,0,1,{FFmpegNumber(size * 0.075)},0,2,{side},{side},{margin},1\n");
        }
        script.Append("\n[Events]\nFormat: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\n");
        foreach (var line in Lines(words, tall ? 20 : 38))
        {
            string style = (line.Words[0].Role == AudioRole.Chat ? AudioRole.Chat : AudioRole.Microphone).ToString();
            for (int i = 0; i < line.Words.Count; i++)
            {
                double start = line.Words[i].Start - from, end = (i + 1 < line.Words.Count ? line.Words[i + 1].Start : line.End) - from;
                if (end <= 0 || end - start < 0.01) continue;
                script.Append(CultureInfo.InvariantCulture, $"Dialogue: 0,{Time(start)},{Time(end)},{style},,0,0,0,,");
                if (i == 0 && start > 0) script.Append("{\\fad(80,0)}");
                // Lecture ou arrêt sur image au milieu du mot : il est déjà orange.
                string current = start < 0 ? $"{{\\c{Accent}\\1a{Now}\\3a{Now}}}" : $"{{\\c{Ink}\\1a{Now}\\3a{Now}\\t(0,90,\\c{Accent})}}";
                for (int j = 0; j < line.Words.Count; j++)
                {
                    string look = j < i ? $"{{\\c{Ink}\\1a{Now}\\3a{Now}}}" : j > i ? $"{{\\c{Ink}\\1a{Later}\\3a{Later}}}" : current;
                    script.Append(j > 0 ? " " : "").Append(look).Append(Safe(line.Words[j].Text));
                }
                script.Append('\n');
            }
        }
        return script.ToString();
    }

    private static string FFmpegNumber(double value) => Library.FFmpegTool.Number(Math.Round(value, 2));

    private static string Safe(string text) => text.Replace('\\', '/').Replace('{', '(').Replace('}', ')').Replace('\n', ' ').Replace('\r', ' ');

    private static string Time(double seconds)
    {
        long hundredths = Math.Max(0, (long)Math.Round(seconds * 100));
        return string.Create(CultureInfo.InvariantCulture, $"{hundredths / 360000}:{hundredths / 6000 % 60:00}:{hundredths / 100 % 60:00}.{hundredths % 100:00}");
    }
}
