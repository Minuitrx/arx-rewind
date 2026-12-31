using System.Buffers.Binary;
using Arx.Core.Clips;
using Arx.Core.Replay;
using Arx.Core.Util;

namespace Arx.Core.Tests;

internal static class Fake
{
    public const int Fps = 60;
    public const int GopFrames = 120;

    public static EpochInfo Epoch(string game = "Jeu", long? origin = null) => new()
    {
        Id = Guid.NewGuid(),
        OriginTicks = origin ?? 0,
        OriginUtc = new DateTime(2026, 12, 31, 20, 0, 0, DateTimeKind.Utc),
        Game = game,
        Encoder = "factice",
        Streams = [new StreamInfo { Kind = StreamKind.Video, Codec = "h264", Width = 1920, Height = 1080, Fps = Fps, ExtraData = [1, 2, 3] }],
    };

    /// <summary>Le contenu porte le numéro d'image, pour vérifier l'ordre et l'intégrité.</summary>
    public static byte[] Payload(int frame, int size = 2000)
    {
        byte[] data = new byte[size];
        new Random(frame).NextBytes(data);
        BinaryPrimitives.WriteInt32LittleEndian(data, frame);
        return data;
    }

    public static PacketHeader Header(int frame, int size) =>
        new(0, frame % GopFrames == 0 ? PacketFlags.Key : PacketFlags.None, frame * 1500L, frame * 1500L, 1500, size);

    public static void Feed(ReplayBuffer buffer, int fromFrame, int count, int size = 2000)
    {
        for (int i = fromFrame; i < fromFrame + count; i++) buffer.OnPacket(Header(i, size), Payload(i, size));
    }

    public static long FrameTicks(int frame) => frame * Clock.TicksPerSecond / Fps;
}

internal sealed class TempFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("arx-tests-").FullName;
    public string Sub(string name) => System.IO.Path.Combine(Path, name);
    public void Dispose()
    {
        try { Directory.Delete(Path, true); } catch (IOException) { }
    }
}

internal sealed class FakeSource : IReplaySource
{
    public ReplayBuffer? Buffer { get; set; }
    public bool IsLive { get; set; } = true;
    public int Hurries;
    public void Hurry() => Interlocked.Increment(ref Hurries);
}

/// <summary>Écrit la liste des numéros d'images, une par ligne.</summary>
internal sealed class FakeWriter : IClipWriter
{
    public Func<string, bool>? FailWhen { get; set; }
    public TimeSpan Delay { get; set; }

    public void Write(ClipContent content, string path)
    {
        if (Delay > TimeSpan.Zero) Thread.Sleep(Delay);
        if (FailWhen?.Invoke(path) == true) throw new IOException("Disque plein (simulé)");
        using var output = new StreamWriter(path);
        foreach (var packet in content.Packets)
        {
            int frame = BinaryPrimitives.ReadInt32LittleEndian(packet.Payload.Span);
            Assert.Equal(Fake.Payload(frame, packet.Header.Size), packet.Payload.ToArray());
            output.WriteLine($"{frame} {packet.Header.Pts} {(packet.Header.IsKey ? "I" : "P")}");
        }
    }

    public static List<int> Frames(string path) => [.. File.ReadLines(path).Select(l => int.Parse(l.Split(' ')[0]))];
}
