using Arx.Core.Config;

namespace Arx.Core.Capture;

public readonly record struct PixelRect(int X, int Y, int Width, int Height);

/// <summary>Calculs de taille et de débit de la vidéo.</summary>
public static class VideoFormat
{
    /// <summary>Largeur maximale acceptée par les encodeurs H.264 matériels.</summary>
    public const int MaxH264Side = 4096;

    /// <summary>
    /// Taille de sortie fixée au début d'une partie. Elle garde les proportions de la source et
    /// reste paire, comme l'exige le format 4:2:0.
    /// </summary>
    public static (int Width, int Height) OutputSize(int sourceWidth, int sourceHeight, int maxHeight, VideoCodec codec)
    {
        double scale = 1;
        if (maxHeight > 0) scale = Math.Min(scale, (double)maxHeight / sourceHeight);
        if (codec == VideoCodec.H264) scale = Math.Min(scale, (double)MaxH264Side / Math.Max(sourceWidth, sourceHeight));
        return (Even(sourceWidth * scale), Even(sourceHeight * scale));

        static int Even(double value) => Math.Max(128, (int)Math.Round(value / 2) * 2);
    }

    /// <summary>
    /// Zone de sortie qui contient l'image sans la déformer. Sert quand le jeu change de résolution
    /// en cours de partie : la vidéo garde sa taille, avec des bandes noires si besoin.
    /// </summary>
    public static PixelRect Fit(int sourceWidth, int sourceHeight, int outputWidth, int outputHeight)
    {
        double scale = Math.Min((double)outputWidth / sourceWidth, (double)outputHeight / sourceHeight);
        int width = Math.Clamp((int)Math.Round(sourceWidth * scale / 2) * 2, 2, outputWidth);
        int height = Math.Clamp((int)Math.Round(sourceHeight * scale / 2) * 2, 2, outputHeight);
        return new PixelRect((outputWidth - width) / 4 * 2, (outputHeight - height) / 4 * 2, width, height);
    }

    /// <summary>Débit moyen visé, en bits par seconde.</summary>
    public static long Bitrate(int width, int height, int fps, VideoQuality quality, VideoCodec codec)
    {
        // Référence en 1080p60 H.264. Les grandes images demandent moins de bits par pixel,
        // et doubler la cadence ne double pas l'information.
        double reference = quality switch
        {
            VideoQuality.Light => 9e6,
            VideoQuality.Standard => 16e6,
            VideoQuality.High => 28e6,
            _ => 45e6,
        };
        double pixels = Math.Pow(width * (double)height / (1920.0 * 1080.0), 0.8);
        double cadence = Math.Pow(fps / 60.0, 0.7);
        double efficiency = codec == VideoCodec.H264 ? 1 : 0.7;
        return (long)Math.Clamp(reference * pixels * cadence * efficiency, 2e6, 120e6);
    }
}
