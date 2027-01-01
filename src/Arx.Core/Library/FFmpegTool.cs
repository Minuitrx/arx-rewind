using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Arx.Core.Replay;

namespace Arx.Core.Library;

public sealed record MediaTrack(int Index, AudioRole Role);

public sealed record MediaInfo
{
    public required double Seconds { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required double Fps { get; init; }
    public required string VideoCodec { get; init; }

    /// <summary>Pistes de son, dans l'ordre du fichier. Vide pour un clip muet.</summary>
    public required MediaTrack[] Audio { get; init; }

    /// <summary>Heure UTC exacte de la première image, si le clip vient d'ARX REWIND.</summary>
    public DateTime? StartUtc { get; init; }

    /// <summary>Nom choisi par la personne qui a envoyé ce point de vue.</summary>
    public string? Player { get; init; }
}

public sealed class ToolException(string tool, int code, string errors)
    : Exception($"{tool} a échoué ({code}) : {(errors.Length > 600 ? errors[^600..] : errors).Trim()}");

/// <summary>Pilote ffmpeg.exe et ffprobe.exe, livrés avec l'application. Rien ne tourne hors d'une demande de l'utilisateur.</summary>
public sealed class FFmpegTool(string folder)
{
    public string Folder { get; } = folder;

    public ProcessStartInfo Command(string tool, IEnumerable<string> arguments, string? folder = null)
    {
        var start = new ProcessStartInfo(Path.Combine(Folder, tool + (OperatingSystem.IsWindows() ? ".exe" : "")))
        {
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = folder ?? "",
        };
        if (!OperatingSystem.IsWindows()) start.Environment["LD_LIBRARY_PATH"] = Path.Combine(Folder, "..", "lib");
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        return start;
    }

    public static string Number(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);

    public async Task<string> RunAsync(string tool, IEnumerable<string> arguments, Action<string>? onLine = null, CancellationToken cancel = default, string? folder = null)
    {
        using var process = Process.Start(Command(tool, arguments, folder)) ?? throw new InvalidOperationException($"{tool} n'a pas démarré.");
        try { process.PriorityClass = ProcessPriorityClass.BelowNormal; }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        process.StandardInput.Close();
        var errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
        var output = new System.Text.StringBuilder();
        try
        {
            while (await process.StandardOutput.ReadLineAsync(cancel) is { } line)
            {
                output.AppendLine(line);
                onLine?.Invoke(line);
            }
            await process.WaitForExitAsync(cancel);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill();
            await process.WaitForExitAsync(CancellationToken.None);
            throw;
        }
        if (process.ExitCode != 0) throw new ToolException(tool, process.ExitCode, await errors);
        return output.ToString();
    }

    public async Task<MediaInfo> ProbeAsync(string path, CancellationToken cancel = default)
    {
        string json = await RunAsync("ffprobe", ["-v", "error", "-show_format", "-show_streams", "-of", "json", path], cancel: cancel);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        int width = 0, height = 0, audioIndex = 0;
        double fps = 60, seconds = 0;
        string codec = "";
        var tracks = new List<MediaTrack>();
        foreach (var stream in root.GetProperty("streams").EnumerateArray())
        {
            string kind = Text(stream, "codec_type");
            if (kind == "video" && codec.Length == 0)
            {
                codec = Text(stream, "codec_name");
                width = stream.GetProperty("width").GetInt32();
                height = stream.GetProperty("height").GetInt32();
                string[] rate = Text(stream, "avg_frame_rate").Split('/');
                if (rate.Length == 2 && Parse(rate[1]) > 0 && Parse(rate[0]) > 0) fps = Parse(rate[0]) / Parse(rate[1]);
            }
            else if (kind == "audio")
            {
                string name = stream.TryGetProperty("tags", out var tags) ? Text(tags, "handler_name") : "";
                var role = name.StartsWith("arx-", StringComparison.Ordinal) && Enum.TryParse<AudioRole>(name[4..], ignoreCase: true, out var known) ? known : AudioRole.Mix;
                tracks.Add(new MediaTrack(audioIndex++, role));
            }
        }
        var format = root.GetProperty("format");
        seconds = Parse(Text(format, "duration"));
        if (codec.Length == 0) throw new InvalidDataException("Aucune image dans ce fichier.");
        var (start, player) = format.TryGetProperty("tags", out var all) ? Stamp(Text(all, "comment")) : default;
        return new MediaInfo
        {
            Seconds = seconds, Width = width, Height = height, Fps = Math.Clamp(fps, 1, 240), VideoCodec = codec, Audio = [.. tracks],
            StartUtc = start, Player = player,
        };
    }

    private static (DateTime? Start, string? Player) Stamp(string comment)
    {
        if (!comment.StartsWith('{')) return default;
        try
        {
            using var stamp = JsonDocument.Parse(comment);
            DateTime? date = stamp.RootElement.TryGetProperty("startUtc", out var start) && start.ValueKind == JsonValueKind.String && start.TryGetDateTime(out var read) ? read.ToUniversalTime() : null;
            // Ce nom vient d'un fichier reçu : il est affiché, jamais interprété, et reste court.
            string? player = stamp.RootElement.TryGetProperty("player", out var name) && name.ValueKind == JsonValueKind.String ? new string([.. name.GetString()!.Where(c => !char.IsControl(c)).Take(24)]).Trim() : null;
            return (date, string.IsNullOrEmpty(player) ? null : player);
        }
        catch (JsonException)
        {
            return default;
        }
    }

    private static string Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) ? value.ToString() : "";

    private static double Parse(string text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : 0;

    /// <summary>
    /// Bande de vignettes côte à côte, réparties sur le clip. Seules les images clés sont décodées :
    /// une fraction de seconde par clip.
    /// </summary>
    public async Task MakeStripAsync(string clip, double seconds, int count, int width, int height, string target, CancellationToken cancel = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        string temporary = target + ".tmp.jpg";
        double step = Math.Max(seconds / count, 0.05);
        await RunAsync("ffmpeg",
        [
            "-v", "error", "-y", "-skip_frame", "nokey", "-i", clip, "-an",
            "-vf", $"fps=1/{Number(step)}:start_time=0:round=near,scale={width}:{height}:force_original_aspect_ratio=increase,crop={width}:{height},tpad=stop={count}:stop_mode=clone,tile={count}x1",
            "-frames:v", "1", "-q:v", "4", temporary,
        ], cancel: cancel);
        File.Move(temporary, target, overwrite: true);
    }

    /// <summary>Durée d'un fichier de son. Une image de pochette ne gêne pas.</summary>
    public async Task<double> SoundSecondsAsync(string path, CancellationToken cancel = default)
    {
        string text = await RunAsync("ffprobe", ["-v", "error", "-select_streams", "a:0", "-show_entries", "stream=codec_type:format=duration", "-of", "default=noprint_wrappers=1", path], cancel: cancel);
        string[] lines = text.Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries);
        if (!lines.Contains("codec_type=audio")) throw new InvalidDataException("Aucun son dans ce fichier.");
        return lines.Where(l => l.StartsWith("duration=", StringComparison.Ordinal)).Select(l => Parse(l[9..])).FirstOrDefault();
    }

    /// <summary>Volume moyen d'une piste par tranche de temps. Le son défile sans être gardé en mémoire.</summary>
    public async Task<float[]> LevelsAsync(string clip, int track, double step, CancellationToken cancel = default)
    {
        const int rate = 8000;
        using var process = Process.Start(Command("ffmpeg", ["-v", "error", "-i", clip, "-map", $"0:a:{track}", "-ac", "1", "-af", $"aresample={rate}:async=1:first_pts=0", "-f", "s16le", "pipe:1"]))!;
        process.StandardInput.Close();
        _ = process.StandardError.ReadToEndAsync(CancellationToken.None);
        var levels = new List<float>();
        var block = new byte[(int)(rate * step) * 2];
        try
        {
            while (await process.StandardOutput.BaseStream.ReadAtLeastAsync(block, block.Length, throwOnEndOfStream: false, cancel) is var read && read >= 2)
            {
                double sum = 0;
                for (int i = 0; i + 1 < read; i += 2) { double v = BitConverter.ToInt16(block, i) / 32768.0; sum += v * v; }
                levels.Add((float)Math.Sqrt(sum / (read / 2)));
                if (read < block.Length) break;
            }
        }
        finally
        {
            if (!process.HasExited) process.Kill();
        }
        return [.. levels];
    }

    /// <summary>Forme d'onde d'une piste : la plus forte valeur de chaque tranche, entre 0 et 1.</summary>
    public async Task<float[]> WaveformAsync(string clip, int track, int points, double seconds, CancellationToken cancel = default)
    {
        const int rate = 8000;
        using var process = Process.Start(Command("ffmpeg", ["-v", "error", "-i", clip, "-map", $"0:a:{track}", "-ac", "1", "-ar", $"{rate}", "-f", "s16le", "pipe:1"]))!;
        process.StandardInput.Close();
        _ = process.StandardError.ReadToEndAsync(CancellationToken.None);
        var peaks = new float[points];
        double perPoint = Math.Max(1, seconds * rate / points);
        var buffer = new byte[32768];
        long index = 0;
        int held = 0;
        try
        {
            int read;
            while ((read = await process.StandardOutput.BaseStream.ReadAsync(buffer.AsMemory(held), cancel)) > 0)
            {
                int available = held + read, whole = available & ~1;
                for (int i = 0; i < whole; i += 2, index++)
                {
                    int slot = Math.Min(points - 1, (int)(index / perPoint));
                    peaks[slot] = Math.Max(peaks[slot], Math.Abs(BitConverter.ToInt16(buffer, i)) / 32768f);
                }
                held = available - whole;
                if (held > 0) buffer[0] = buffer[whole];
            }
        }
        finally
        {
            if (!process.HasExited) process.Kill();
        }
        return peaks;
    }
}
