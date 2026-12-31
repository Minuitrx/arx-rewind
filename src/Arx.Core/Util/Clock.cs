using System.Diagnostics;

namespace Arx.Core.Util;

/// <summary>
/// Horloge unique de l'application, en unités de 100 ns basées sur QueryPerformanceCounter.
/// C'est aussi la base de temps de Windows.Graphics.Capture.
/// </summary>
public static class Clock
{
    public const long TicksPerSecond = 10_000_000;
    public const long TicksPerMillisecond = 10_000;

    public static long Now => FromStopwatch(Stopwatch.GetTimestamp());

    public static long FromStopwatch(long timestamp) =>
        Stopwatch.Frequency == TicksPerSecond
            ? timestamp
            : (long)((Int128)timestamp * TicksPerSecond / Stopwatch.Frequency);

    public static long Seconds(double seconds) => (long)Math.Round(seconds * TicksPerSecond);

    public static double ToSeconds(long ticks) => (double)ticks / TicksPerSecond;

    /// <summary>Heure UTC correspondant à un instant de l'horloge.</summary>
    public static DateTime ToUtc(long ticks) => DateTime.UtcNow.AddTicks(ticks - Now);
}

/// <summary>Base de temps des paquets : 90 kHz, exacte pour 24, 25, 30, 50, 60, 120 et 144 images/s.</summary>
public static class MediaTime
{
    public const int Rate = 90_000;

    public static long FromTicks(long ticks) => ticks * 9 / 1000;

    public static long ToTicks(long media) => media * 1000 / 9;

    public static double ToSeconds(long media) => (double)media / Rate;
}
