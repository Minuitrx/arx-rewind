using System.Diagnostics;
using System.Runtime.InteropServices;
using Arx.Core.Library;
using Arx.Core.Replay;
using Arx.Core.Util;

namespace Arx.Core.Pov;

/// <summary>Lit les sons de deux clips et trouve leur décalage.</summary>
public sealed class PovSync(FFmpegTool tool)
{
    /// <summary>Au-delà, le calage n'y gagne rien et la mémoire y perd.</summary>
    private const double Longest = 150, LongestUnknown = 600;

    /// <param name="from">Début de la partie qui intéresse dans le clip principal.</param>
    public async Task<SyncResult> RunAsync(string mine, MediaInfo mineMedia, double from, double to, string theirs, MediaInfo theirMedia, CancellationToken cancel = default)
    {
        long started = Clock.Now;
        double? clock = mineMedia.StartUtc is { } a && theirMedia.StartUtc is { } b ? (a - b).TotalSeconds : null;
        // Deux dates éloignées ne parlent pas du même moment : un clip a pu être recopié ou remonté.
        if (clock is { } far && (from + far > theirMedia.Seconds + 60 || to + far < -60)) clock = null;
        to = Math.Min(Math.Min(to, mineMedia.Seconds), from + Longest);
        var own = await PrintsAsync(mine, mineMedia, from, to, cancel);

        SyncResult? result = null;
        if (clock is { } expected)
        {
            const double around = 15;
            double first = Math.Clamp(from + expected - around, 0, theirMedia.Seconds), last = Math.Clamp(to + expected + around, 0, theirMedia.Seconds);
            if (last - first > 3)
            {
                var near = await PrintsAsync(theirs, theirMedia, first, last, cancel);
                result = Shift(await Task.Run(() => SoundMatch.Solve(own, near, expected + from - first, around), cancel), first - from);
            }
            result ??= new SyncResult(expected, SyncMethod.Clock);
        }
        // Une horloge mal réglée trompe de plusieurs minutes : le son a alors le dernier mot.
        if (result is null or { Method: SyncMethod.Clock or SyncMethod.None })
        {
            double last = Math.Min(theirMedia.Seconds, LongestUnknown);
            var all = await PrintsAsync(theirs, theirMedia, 0, last, cancel);
            var wide = Shift(await Task.Run(() => SoundMatch.Solve(own, all, null, Math.Max(last, to - from)), cancel), -from);
            if (wide.Method != SyncMethod.None) result = wide;
        }
        result ??= new SyncResult(0, SyncMethod.None);
        Log.Info("multi-pov", $"Décalage {result.Offset:0.000} s par {result.Method}, horloges {clock?.ToString("0.000") ?? "inconnues"}, retard Discord {(result.Delay * 1000)?.ToString("0") ?? "?"} ms, en {TimeSpan.FromTicks(Clock.Now - started).TotalSeconds:0.0} s");
        return result;
    }

    private static SyncResult Shift(SyncResult result, double by) => result with { Offset = result.Offset + by };

    private async Task<Dictionary<AudioRole, SoundPrint?>> PrintsAsync(string path, MediaInfo media, double from, double to, CancellationToken cancel)
    {
        var tracks = media.Audio.GroupBy(t => t.Role).Select(g => g.First()).ToList();
        var prints = await Task.WhenAll(tracks.Select(async t => (t.Role, Print: SoundPrint.Of(await SamplesAsync(path, t.Index, from, to - from, cancel)))));
        return prints.ToDictionary(p => p.Role, p => p.Print);
    }

    public Task<float[]> SamplesAsync(string path, int track, double from, double length, CancellationToken cancel) => Task.Run(() =>
    {
        using var process = Process.Start(tool.Command("ffmpeg",
            ["-v", "error", "-ss", FFmpegTool.Number(from), "-t", FFmpegTool.Number(length), "-i", path, "-map", $"0:a:{track}", "-ac", "1", "-af", $"aresample={SoundPrint.Rate}:async=1:first_pts=0", "-f", "f32le", "pipe:1"]))!;
        using var stop = cancel.Register(() => { try { process.Kill(); } catch (InvalidOperationException) { } });
        var errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
        using var data = new MemoryStream();
        process.StandardOutput.BaseStream.CopyTo(data);
        process.WaitForExit();
        cancel.ThrowIfCancellationRequested();
        if (process.ExitCode != 0) throw new ToolException("ffmpeg", process.ExitCode, errors.Result);
        return MemoryMarshal.Cast<byte, float>(data.GetBuffer().AsSpan(0, (int)data.Length & ~3)).ToArray();
    }, cancel);

    /// <summary>À quel point il se passe quelque chose pour cette personne : sa voix d'abord, son jeu ensuite.</summary>
    /// <param name="offset">Décalage de ce fichier par rapport au clip principal.</param>
    public async Task<float[]> ActivityAsync(string path, MediaInfo media, double offset, double from, double to, CancellationToken cancel = default)
    {
        int steps = (int)Math.Ceiling((to - from) / PovDirector.Step);
        var total = new float[steps];
        double first = Math.Max(0, from + offset), last = Math.Min(media.Seconds, to + offset);
        int lead = (int)Math.Round((first - from - offset) / PovDirector.Step);
        for (int i = 0; i < steps; i++) if (from + offset + (i + 0.5) * PovDirector.Step is var at && (at < first || at > last)) total[i] = -1;
        if (last - first < 1) return total;
        (AudioRole Role, float Weight)[] roles = media.Audio.Any(t => t.Role == AudioRole.Microphone) ? [(AudioRole.Microphone, 0.65f), (AudioRole.Game, 0.35f)] : [(AudioRole.Mix, 1)];
        foreach (var (role, weight) in roles)
        {
            if (media.Audio.FirstOrDefault(t => t.Role == role) is not { } track) continue;
            var levels = PovDirector.Levels(await SamplesAsync(path, track.Index, first, last - first, cancel), SoundPrint.Rate);
            for (int i = 0; i < levels.Length && i + lead < steps; i++) if (total[i + lead] >= 0) total[i + lead] += levels[i] * weight;
        }
        return total;
    }
}
