using System.Diagnostics;
using Arx.Core.Library;

namespace Arx.Core.Shield;

/// <summary>Lit le texte d'une image BGRA. Sous Windows, c'est la reconnaissance intégrée au système.</summary>
public interface ITextReader : IDisposable
{
    Task<IReadOnlyList<TextLine>> ReadAsync(byte[] bgra, int width, int height);
}

/// <summary>Une zone à cacher, avec les instants où elle est visible, en secondes dans le fichier.</summary>
public sealed record ShieldZone(SecretKind Kind, string Text, Box Box, double Start, double End);

/// <summary>Suit les découvertes d'une image à l'autre et en fait des zones.</summary>
public sealed class ShieldTracker(double step)
{
    private sealed record Track(SecretKind Kind, string Text, Box Box, double Largest, double First, double Last);

    // Une lecture ratée entre deux réussites ne doit pas laisser l'information visible.
    private const double SamePlaceGap = 5;
    private readonly List<Track> _tracks = [];

    public void Add(double time, IEnumerable<Secret> secrets)
    {
        foreach (var secret in secrets)
        {
            int index = _tracks.FindIndex(t => t.Kind == secret.Kind && Follows(t, secret, time));
            if (index < 0) _tracks.Add(new Track(secret.Kind, secret.Text, secret.Box, secret.Box.Area, time, time));
            else
            {
                var track = _tracks[index];
                _tracks[index] = track with { Box = track.Box.Union(secret.Box), Largest = Math.Max(track.Largest, secret.Box.Area), Last = time, Text = secret.Text.Length > track.Text.Length ? secret.Text : track.Text };
            }
        }
    }

    private bool Follows(Track track, Secret secret, double time)
    {
        double gap = time - track.Last;
        if (track.Box.Overlap(secret.Box) > 0.5) return gap <= SamePlaceGap;
        // Texte qui glisse : on le suit, tant que la zone ne finit pas par couvrir tout l'écran.
        return gap <= step * 2.5 && track.Box.Intersect(secret.Box).Area > 0 && track.Box.Union(secret.Box).Area <= 2.5 * Math.Max(track.Largest, secret.Box.Area);
    }

    /// <param name="aspect">Largeur de l'image divisée par sa hauteur.</param>
    public List<ShieldZone> Finish(double from, double to, double aspect) =>
    [
        .. _tracks.Select(t =>
        {
            double margin = Math.Clamp(t.Box.Height * 0.35, 0.004, 0.02);
            return new ShieldZone(t.Kind, t.Text, t.Box.Grow(margin / aspect, margin), Math.Max(from, t.First - step), Math.Min(to, t.Last + step));
        }).OrderBy(z => z.Start).ThenBy(z => z.Box.Y),
    ];
}

/// <summary>Parcourt un clip, deux images par seconde, et propose les zones à cacher.</summary>
public sealed class ShieldScanner(FFmpegTool tool)
{
    public const double Step = 0.5;

    public async Task<List<ShieldZone>> RunAsync(string clip, MediaInfo media, double from, double to, IReadOnlyList<string> names, ITextReader reader,
        IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        // Un petit texte se lit mal : les petites vidéos sont agrandies, les très grandes réduites.
        int width = Math.Clamp(media.Width, 1600, 2560) & ~1, height = (int)Math.Round((double)width * media.Height / media.Width / 2) * 2;
        using var process = Process.Start(tool.Command("ffmpeg",
        [
            "-v", "error", "-ss", FFmpegTool.Number(from), "-t", FFmpegTool.Number(to - from), "-i", clip, "-an",
            "-vf", $"fps={FFmpegTool.Number(1 / Step)}:round=down,scale={width}:{height}:flags=bicubic", "-pix_fmt", "bgra", "-f", "rawvideo", "pipe:1",
        ])) ?? throw new InvalidOperationException("ffmpeg n'a pas démarré.");
        process.StandardInput.Close();
        var errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
        using var stop = cancel.Register(() => { try { process.Kill(); } catch (InvalidOperationException) { } });

        var tracker = new ShieldTracker(Step);
        var frame = new byte[width * height * 4];
        int count = 0;
        while (await process.StandardOutput.BaseStream.ReadAtLeastAsync(frame, frame.Length, throwOnEndOfStream: false, CancellationToken.None) == frame.Length)
        {
            cancel.ThrowIfCancellationRequested();
            double time = from + count++ * Step;
            tracker.Add(time, SensitiveText.Find(await reader.ReadAsync(frame, width, height), names));
            progress?.Report(Math.Clamp((time - from) / Math.Max(0.1, to - from), 0, 1));
        }
        cancel.ThrowIfCancellationRequested();
        await process.WaitForExitAsync(CancellationToken.None);
        if (process.ExitCode != 0) throw new ToolException("ffmpeg", process.ExitCode, await errors);
        return tracker.Finish(from, to, (double)media.Width / media.Height);
    }
}
