using Arx.Core.Replay;
using Arx.Core.Util;

namespace Arx.Core.Clips;

/// <summary>Les paquets d'un clip, rebasés à zéro sur sa première image clé.</summary>
public sealed class ClipContent
{
    public required EpochInfo Epoch { get; init; }
    public required DateTime StartUtc { get; init; }
    public required long StartTicks { get; init; }
    public required long EndTicks { get; init; }
    public required IEnumerable<SegmentPacket> Packets { get; init; }
    public double Seconds => Clock.ToSeconds(EndTicks - StartTicks);
}

public static class ClipReader
{
    /// <summary>
    /// Prépare la lecture d'une portion. Le clip commence à l'image clé précédant le début demandé,
    /// ce qui évite tout ré-encodage. Renvoie nul si la portion ne contient aucune image clé.
    /// </summary>
    public static ClipContent? Open(ReplaySlice slice, long fromTicks, long toTicks)
    {
        var epoch = slice.Epoch;
        long fromPts = MediaTime.FromTicks(fromTicks - epoch.OriginTicks);
        long toPts = MediaTime.FromTicks(toTicks - epoch.OriginTicks);

        int first = -1;
        KeyframeMark start = default;
        for (int i = 0; i < slice.Segments.Count; i++)
        {
            if (slice.Segments[i].KeyframeAtOrBefore(fromPts) is not { } mark) continue;
            if (first >= 0 && mark.Pts > fromPts) break;
            first = i;
            start = mark;
        }
        if (first < 0 || start.Pts >= toPts) return null;

        long startTicks = epoch.OriginTicks + MediaTime.ToTicks(start.Pts);
        long endTicks = Math.Min(toTicks, slice.Segments[^1].EndTicks);
        return new ClipContent
        {
            Epoch = epoch,
            StartUtc = epoch.OriginUtc.AddTicks(startTicks - epoch.OriginTicks),
            StartTicks = startTicks,
            EndTicks = endTicks,
            Packets = Read(slice.Segments, first, start, toPts),
        };
    }

    private static IEnumerable<SegmentPacket> Read(IReadOnlyList<Segment> segments, int first, KeyframeMark start, long toPts)
    {
        for (int i = first; i < segments.Count; i++)
        {
            foreach (var packet in segments[i].ReadPackets(i == first ? start.Offset : segments[i].HeaderLength))
            {
                var header = packet.Header;
                if (header.Pts < start.Pts || header.Pts >= toPts) continue;
                yield return packet with { Header = header with { Pts = header.Pts - start.Pts, Dts = header.Dts - start.Pts } };
            }
        }
    }
}
