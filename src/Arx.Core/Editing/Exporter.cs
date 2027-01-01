using System.Globalization;
using Arx.Core.Library;
using Arx.Core.Replay;
using Arx.Core.Util;

namespace Arx.Core.Editing;

public sealed record ExportSettings
{
    /// <summary>Taille à ne pas dépasser, en octets. Nul : qualité maximale.</summary>
    public long? MaxBytes { get; init; }

    /// <summary>Encodeurs H.264 à essayer, du plus rapide au plus compatible.</summary>
    public IReadOnlyList<string> Encoders { get; init; } = OperatingSystem.IsWindows()
        ? ["h264_amf", "h264_nvenc", "h264_qsv", "h264_mf", "libopenh264"]
        : ["libopenh264"];

    /// <summary>
    /// Pour un ami qui montera la même action : pistes de son séparées, heure exacte et nom gardés.
    /// Le morceau part tel quel, sans la vue ni le texte du montage.
    /// </summary>
    public bool ForFriend { get; init; }
    public string? Player { get; init; }

    /// <summary>Interdit la recopie sans ré-encodage, par exemple pour un export compressé.</summary>
    public bool ForceEncode { get; init; }
}

public sealed record ExportResult(string Path, long Bytes, bool Copied, string Encoder, int Width, int Height, TimeSpan Elapsed);

/// <summary>Produit le fichier final d'un montage.</summary>
public sealed class Exporter(FFmpegTool tool)
{
    private const int AudioBitrate = 160_000;
    private const int MaxTries = 4;
    private static string? s_workingEncoder;

    public async Task<ExportResult> RunAsync(EditProject project, string target, ExportSettings settings, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        project.Validated();
        if (settings.ForFriend)
        {
            var part = project.Parts[0];
            project = new EditProject { Parts = [part with { Speed = 1, View = new EditView(), Angles = [], Words = [] }] };
        }
        long started = Clock.Now;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        string temporary = target + ".partiel.mp4";
        try
        {
            if (project.CanCopy && !settings.ForceEncode)
            {
                await CopyAsync(project, temporary, settings, cancel);
                long bytes = new FileInfo(temporary).Length;
                if (settings.MaxBytes is null || bytes <= settings.MaxBytes)
                {
                    await PatientlyAsync(() => File.Move(temporary, target, overwrite: true));
                    progress?.Report(1);
                    var media = project.Parts[0].Media;
                    return new ExportResult(target, bytes, true, "", media.Width, media.Height, TimeSpan.FromTicks(Clock.Now - started));
                }
            }

            var plan = PlanVideo(project, settings.MaxBytes, settings.ForFriend ? FriendAudio(project.Parts[0].Media).Sum(a => a.Bitrate) : AudioBitrate);
            for (int attempt = 1; ; attempt++)
            {
                string encoder = await EncodeAsync(project, plan, temporary, settings, progress, cancel);
                long bytes = new FileInfo(temporary).Length;
                if (settings.MaxBytes is { } limit && bytes > limit)
                {
                    Log.Info("export", $"{bytes / 1e6:0.00} Mo pour {limit / 1e6:0.00} Mo visés, nouvel essai plus compact.");
                    if (attempt >= MaxTries) throw new InvalidOperationException("Impossible de descendre sous la taille demandée. Raccourcis le clip.");
                    plan = plan with { Bitrate = (int)(plan.Bitrate * (double)limit / bytes * 0.94) };
                    continue;
                }
                await PatientlyAsync(() => File.Move(temporary, target, overwrite: true));
                progress?.Report(1);
                return new ExportResult(target, bytes, false, encoder, plan.Width, plan.Height, TimeSpan.FromTicks(Clock.Now - started));
            }
        }
        finally
        {
            try
            {
                if (File.Exists(temporary)) await PatientlyAsync(() => File.Delete(temporary));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Warn("export", $"Fichier de travail non supprimé : {e.Message}");
            }
        }
    }

    /// <summary>Sous Windows, un antivirus garde souvent un fichier neuf ouvert un instant de plus.</summary>
    private static async Task PatientlyAsync(Action action)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && attempt < 25)
            {
                await Task.Delay(100);
            }
        }
    }

    /// <summary>
    /// Recopie les images. Le fichier commence à l'image clé précédente, et une liste d'édition MP4
    /// indique aux lecteurs où démarrer : la coupe reste exacte sans rien ré-encoder.
    /// </summary>
    private Task CopyAsync(EditProject project, string target, ExportSettings settings, CancellationToken cancel)
    {
        var part = project.Parts[0];
        return tool.RunAsync("ffmpeg",
        [
            "-v", "error", "-y", "-ss", FFmpegTool.Number(part.In), "-i", part.Path, "-t", FFmpegTool.Number(part.Out - part.In),
            "-map", "0:v:0", "-map", "0:a?", "-c", "copy", "-map_metadata", "-1", .. Stamp(part, settings.Player, [.. part.Media.Audio.Select(a => a.Role)]), "-movflags", "+faststart", "-avoid_negative_ts", "disabled", target,
        ], cancel: cancel);
    }

    /// <summary>L'heure exacte et le rôle de chaque piste : sans eux, ni Multi-POV ni volumes séparés.</summary>
    private static string[] Stamp(EditPart part, string? player, AudioRole[] roles)
    {
        var tags = new List<string>();
        for (int i = 0; i < roles.Length; i++) tags.AddRange([$"-metadata:s:a:{i}", "handler_name=arx-" + roles[i].ToString().ToLowerInvariant()]);
        if (part.Media.StartUtc is not { } start && player is null) return [.. tags];
        var stamp = new System.Text.Json.Nodes.JsonObject { ["arx"] = 1 };
        if (part.Media.StartUtc is { } first) stamp["startUtc"] = first.AddSeconds(part.In).ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture);
        if (!string.IsNullOrWhiteSpace(player)) stamp["player"] = player;
        return [.. tags, "-metadata", "comment=" + stamp.ToJsonString()];
    }

    /// <summary>Le mélange pour écouter, les pistes séparées pour caler et remonter.</summary>
    private static List<(MediaTrack Track, int Bitrate)> FriendAudio(MediaInfo media) =>
        [.. media.Audio.Select(t => (t, t.Role == AudioRole.Mix ? 96_000 : 40_000))];

    internal sealed record VideoPlan(int Width, int Height, double Fps, int Bitrate);

    /// <summary>Choisit résolution et débit : mieux vaut une image nette en 720p que bouillie en 1440p.</summary>
    internal static VideoPlan PlanVideo(EditProject project, long? maxBytes, int audioBitrate = AudioBitrate)
    {
        var (width, height) = project.OutputSize;
        double fps = Math.Min(60, project.Parts.Max(p => p.Media.Fps));
        if (maxBytes is null)
            return new VideoPlan(width, height, fps, (int)Math.Clamp(width * height * fps * 0.14, 4_000_000, 60_000_000));

        double budget = maxBytes.Value * 8 * 0.955 / project.Seconds - audioBitrate;
        if (budget < 120_000) throw new InvalidOperationException("Ce montage est trop long pour cette taille. Raccourcis-le ou augmente la limite.");
        double best = Math.Min(budget, width * height * fps * 0.14);
        const double enough = 0.045; // bits par pixel sous lesquels le H.264 se dégrade nettement
        if (best / (width * height * fps) < enough && fps > 30) fps = 30;
        double scale = Math.Min(1, Math.Sqrt(best / (width * height * fps * enough)));
        int shortSide = Math.Min(width, height);
        foreach (int side in new[] { 1440, 1080, 900, 720, 540, 480, 360 })
        {
            if (side > shortSide) continue;
            if (side <= shortSide * scale || side == 360)
            {
                scale = (double)side / shortSide;
                break;
            }
        }
        return new VideoPlan((int)Math.Round(width * scale / 2) * 2, (int)Math.Round(height * scale / 2) * 2, fps, (int)best);
    }

    private async Task<string> EncodeAsync(EditProject project, VideoPlan plan, string target, ExportSettings settings, IProgress<double>? progress, CancellationToken cancel)
    {
        var graph = FilterGraph.Build(project, plan.Width, plan.Height, plan.Fps, video: true, audio: !settings.ForFriend);
        List<string> sound = ["-map", "[audio]", "-c:a", "aac", "-b:a", $"{AudioBitrate}"];
        if (settings.ForFriend)
        {
            var part = project.Parts[0];
            var tracks = FriendAudio(part.Media);
            sound = ["-c:a", "aac", "-t", FFmpegTool.Number(part.Out - part.In)];
            for (int i = 0; i < tracks.Count; i++) sound.AddRange(["-map", $"0:a:{tracks[i].Track.Index}", $"-b:a:{i}", $"{tracks[i].Bitrate}", $"-ac:a:{i}", tracks[i].Track.Role == AudioRole.Mix ? "2" : "1"]);
            sound.AddRange(Stamp(part, settings.Player, [.. tracks.Select(t => t.Track.Role)]));
        }
        var order = settings.Encoders.OrderBy(e => e == s_workingEncoder ? 0 : 1).ToList();
        Exception? last = null;
        foreach (string encoder in order)
        {
            try
            {
                await tool.RunAsync("ffmpeg",
                [
                    "-v", "error", "-y", "-progress", "pipe:1", "-nostats", .. graph.Inputs,
                    "-filter_complex", graph.Graph, "-map", "[video]",
                    "-c:v", encoder, .. Options(encoder), "-b:v", $"{plan.Bitrate}", "-maxrate", $"{(int)(plan.Bitrate * 1.4)}", "-bufsize", $"{plan.Bitrate * 2L}",
                    "-g", $"{(int)Math.Round(plan.Fps * 2)}", "-pix_fmt", encoder is "h264_mf" or "h264_qsv" or "h264_amf" or "h264_nvenc" ? "nv12" : "yuv420p",
                    "-color_range", "tv", "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709",
                    .. sound, "-map_metadata", "-1", "-movflags", "+faststart", target,
                ], line =>
                {
                    if (progress is null || !line.StartsWith("out_time_us=", StringComparison.Ordinal)) return;
                    if (long.TryParse(line.AsSpan(12), NumberStyles.Integer, CultureInfo.InvariantCulture, out long done))
                        progress.Report(Math.Clamp(done / 1e6 / project.Seconds, 0, 0.99));
                }, cancel, graph.Folder);
                s_workingEncoder = encoder;
                return encoder;
            }
            catch (ToolException e)
            {
                last = e;
                Log.Info("export", $"{encoder} non utilisable ici.");
            }
        }
        throw last ?? new InvalidOperationException("Aucun encodeur disponible.");
    }

    private static string[] Options(string encoder) => encoder switch
    {
        "h264_amf" => ["-usage", "transcoding", "-quality", "quality", "-rc", "vbr_peak"],
        "h264_nvenc" => ["-preset", "p6", "-rc", "vbr", "-profile:v", "high"],
        "h264_qsv" => ["-preset", "slow"],
        "h264_mf" => ["-hw_encoding", "0"],
        _ => ["-rc_mode", "bitrate", "-allow_skip_frames", "0"],
    };
}
