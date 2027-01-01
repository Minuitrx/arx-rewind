using Arx.Core.Editing;
using Arx.Core.Library;
using Arx.Core.Shield;
using Arx.Windows.Ocr;
using Arx.Windows.Shell;
using TerraFX.Interop.Gdiplus;
using static TerraFX.Interop.Gdiplus.Gdiplus;

namespace Arx.Windows.Tests;

/// <summary>Le bouclier de bout en bout, avec la vraie lecture de texte de Windows sur une vraie vidéo.</summary>
public unsafe class ShieldTests
{
    private const int Width = 1920, Height = 1080;

    private static readonly (string Text, float X, float Y, float Size, uint Color)[] Screen =
    [
        ("Connecté : adam.test@example.com", 120, 140, 22, 0xFFF2EFEA),
        ("Serveur 82.64.120.7:27015", 1300, 120, 20, 0xFFFFFFFF),
        ("Minuitrx a éliminé Bob", 1450, 260, 22, 0xFFFFD27F),
        ("Manche 12 - 9   Temps 01:42", 820, 40, 26, 0xFFFFFFFF),
        ("Munitions 24 / 90", 1500, 620, 24, 0xFFFFFFFF),
        ("Discord", 1610, 890, 20, 0xFFFFFFFF),
        ("Bob : tu viens jouer ce soir ?", 1610, 930, 20, 0xFFFFFFFF),
    ];

    private static byte[] Draw()
    {
        Painter.Start();
        var pixels = new uint[Width * Height];
        // Un fond qui varie, comme une image de jeu.
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
                pixels[y * Width + x] = 0xFF000000 | (uint)(30 + 20 * Math.Sin(x / 90.0)) << 16 | (uint)(40 + 20 * Math.Sin(y / 70.0)) << 8 | (uint)(50 + 20 * Math.Sin((x + y) / 110.0));
        fixed (uint* p = pixels)
        {
            GpBitmap* bitmap;
            Assert.Equal(GpStatus.Ok, GdipCreateBitmapFromScan0(Width, Height, Width * 4, 0xE200B, (byte*)p, &bitmap));
            using (var painter = new Painter(bitmap))
                foreach (var (text, x, y, size, color) in Screen)
                {
                    using var font = new Painter.TextFont(size, semibold: false);
                    painter.Text(text, font, color, x, y);
                }
            GdipDisposeImage((GpImage*)bitmap);
        }
        var bytes = new byte[pixels.Length * 4];
        Buffer.BlockCopy(pixels, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    private static string FindRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "ArxRewind.slnx"))) folder = folder.Parent;
        return folder?.FullName ?? throw new DirectoryNotFoundException("Racine du dépôt introuvable.");
    }

    [Fact]
    public void Windows_trouve_les_infos_privees_et_ne_les_lit_plus_apres_l_export()
    {
        using var reader = SystemTextReader.TryOpen();
        Assert.NotNull(reader);
        string folder = Directory.CreateTempSubdirectory("arx-bouclier-").FullName;
        try
        {
            var tool = new FFmpegTool(Path.Combine(FindRoot(), "third_party", "ffmpeg-win64", "bin"));
            string raw = Path.Combine(folder, "image.bgra"), clip = Path.Combine(folder, "clip.mp4"), edited = Path.Combine(folder, "montage.mp4");
            File.WriteAllBytes(raw, Draw());
            tool.RunAsync("ffmpeg", ["-v", "error", "-y", "-f", "rawvideo", "-pix_fmt", "bgra", "-framerate", "30", "-s", $"{Width}x{Height}", "-i", raw,
                "-vf", "loop=loop=119:size=1,format=yuv420p", "-c:v", "libopenh264", "-b:v", "12M", "-g", "30", clip]).GetAwaiter().GetResult();
            var media = tool.ProbeAsync(clip).GetAwaiter().GetResult();
            Assert.Equal(4, media.Seconds, 0.3);

            var report = new System.Text.StringBuilder();
            foreach (var line in reader.ReadAsync(File.ReadAllBytes(raw), Width, Height).GetAwaiter().GetResult())
                report.AppendLine($"Lu : {string.Join(' ', line.Words.Select(w => w.Text))}");
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var scanner = new ShieldScanner(tool);
            string[] names = ["Minuitrx"];
            var zones = scanner.RunAsync(clip, media, 0, media.Seconds, names, reader).GetAwaiter().GetResult();
            foreach (var zone in zones) report.AppendLine($"Zone : {zone}");
            report.AppendLine($"{media.Seconds:0.0} s de vidéo 1080p analysées en {clock.Elapsed.TotalSeconds:0.0} s");
            foreach (var kind in new[] { SecretKind.Email, SecretKind.IpAddress, SecretKind.Name, SecretKind.Notification })
                Assert.True(zones.Count(z => z.Kind == kind) == 1, $"{kind} : {zones.Count(z => z.Kind == kind)} zone(s)\n{report}");
            Assert.True(zones.Count == 4, report.ToString());
            if (Environment.GetEnvironmentVariable("ARX_IMAGES") is { Length: > 0 } images)
            {
                Directory.CreateDirectory(images);
                File.WriteAllText(Path.Combine(images, "bouclier.txt"), report.ToString());
            }

            var part = new EditPart { Path = clip, Media = media, In = 0, Out = media.Seconds, Masks = [.. zones.Select(z => new EditMask(z.Box, z.Start, z.End))] };
            new Exporter(tool).RunAsync(new EditProject { Parts = [part] }, edited, new ExportSettings()).GetAwaiter().GetResult();
            var result = tool.ProbeAsync(edited).GetAwaiter().GetResult();
            var left = scanner.RunAsync(edited, result, 0, result.Seconds, names, reader).GetAwaiter().GetResult();
            Assert.True(left.Count == 0, $"Encore lisible : {string.Join(" | ", left)}");
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
