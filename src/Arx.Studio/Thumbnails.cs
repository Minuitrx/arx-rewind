using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Arx.Core.Clips;
using Arx.Core.Config;
using Arx.Core.Library;
using Arx.Core.Util;
using Avalonia.Media.Imaging;

namespace Arx.Studio;

internal sealed record Preview(Bitmap Image, int Frames, double Seconds);

/// <summary>Fabrique et garde les vignettes. Deux clips à la fois au plus, en basse priorité.</summary>
internal sealed class Thumbnails(FFmpegTool tool, string folder)
{
    public const int Frames = 10, Width = 320, Height = 180;
    private readonly SemaphoreSlim _slots = new(2);

    private string PathFor(ClipFile file)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{file.Path}|{file.Bytes}|{file.Modified.Ticks}"));
        return Path.Combine(folder, Convert.ToHexString(hash, 0, 12) + ".jpg");
    }

    public async Task<Preview?> LoadAsync(ClipFile file, CancellationToken cancel)
    {
        await _slots.WaitAsync(cancel);
        try
        {
            if (file.Kind == CaptureKind.Screenshot)
                return await Task.Run(() =>
                {
                    using var stream = File.OpenRead(file.Path);
                    return new Preview(Bitmap.DecodeToWidth(stream, Width), 1, 0);
                }, cancel);

            string image = PathFor(file), facts = image + ".txt";
            double seconds = 0;
            if (!File.Exists(image) || !File.Exists(facts) ||
                !double.TryParse(await File.ReadAllTextAsync(facts, cancel), NumberStyles.Float, CultureInfo.InvariantCulture, out seconds))
            {
                seconds = (await tool.ProbeAsync(file.Path, cancel)).Seconds;
                await tool.MakeStripAsync(file.Path, seconds, Frames, Width, Height, image, cancel);
                await File.WriteAllTextAsync(facts, FFmpegTool.Number(seconds), cancel);
            }
            return await Task.Run(() => new Preview(new Bitmap(image), Frames, seconds), cancel);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Log.Warn("vignettes", $"{Path.GetFileName(file.Path)} : {e.Message}");
            return null;
        }
        finally
        {
            _slots.Release();
        }
    }

    /// <summary>Oublie les vignettes des clips disparus et les fichiers de partage de la veille.</summary>
    public static void Clean(string folder, TimeSpan age)
    {
        if (!Directory.Exists(folder)) return;
        foreach (string path in Directory.EnumerateFiles(folder))
        {
            try { if (DateTime.UtcNow - File.GetLastAccessTimeUtc(path) > age) File.Delete(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
