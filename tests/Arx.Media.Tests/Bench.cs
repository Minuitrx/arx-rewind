using System.Diagnostics;
using System.Globalization;
using Arx.Core.Capture;
using Arx.Core.Config;
using Arx.Core.Replay;

namespace Arx.Media.Tests;

/// <summary>Outils communs : FFmpeg épinglé, mire numérotée, analyse des fichiers produits.</summary>
internal static class Bench
{
    public const int Width = 640, Height = 360, Fps = 60;

    private static readonly string Root = FindRoot();
    private static string Platform => OperatingSystem.IsWindows() ? "win64" : "linux64";
    private static string Libraries => Path.Combine(Root, "third_party", $"ffmpeg-{Platform}", OperatingSystem.IsWindows() ? "bin" : "lib");

    static Bench() => FFmpegLibrary.Initialize(Libraries);

    public static void Ready() { }

    private static string FindRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "ArxRewind.slnx"))) folder = folder.Parent;
        return folder?.FullName ?? throw new DirectoryNotFoundException("Racine du dépôt introuvable.");
    }

    public static string Run(string tool, params string[] arguments)
    {
        string path = Path.Combine(Root, "third_party", $"ffmpeg-{Platform}", "bin", tool + (OperatingSystem.IsWindows() ? ".exe" : ""));
        var start = new ProcessStartInfo(path) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        if (!OperatingSystem.IsWindows()) start.Environment["LD_LIBRARY_PATH"] = Libraries;
        using var process = Process.Start(start)!;
        var errors = process.StandardError.ReadToEndAsync();
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"{tool} a échoué : {errors.Result}");
        return output;
    }

    public static Dictionary<string, string> Probe(string file)
    {
        string text = Run("ffprobe", "-v", "error", "-count_packets", "-show_entries",
            "stream=codec_name,width,height,nb_read_packets,color_space,color_range,avg_frame_rate:format=duration:format_tags",
            "-of", "default=noprint_wrappers=1", file);
        return text.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim().Split('=', 2)).Where(p => p.Length == 2)
            .GroupBy(p => p[0]).ToDictionary(g => g.Key, g => g.First()[1]);
    }

    /// <summary>Numéros d'images lus dans la mire de chaque image décodée.</summary>
    public static List<int> DecodeNumbers(string file)
    {
        string raw = Path.GetTempFileName();
        try
        {
            Run("ffmpeg", "-v", "error", "-y", "-i", file, "-fps_mode", "passthrough", "-pix_fmt", "gray", "-f", "rawvideo", raw);
            byte[] data = File.ReadAllBytes(raw);
            var numbers = new List<int>();
            for (int offset = 0; offset + Width * Height <= data.Length; offset += Width * Height)
            {
                int value = 0;
                for (int bit = 0; bit < 16; bit++)
                    if (data[offset + 180 * Width + bit * 40 + 20] > 128) value |= 1 << bit;
                numbers.Add(value);
            }
            return numbers;
        }
        finally { File.Delete(raw); }
    }

    public static double Double(string text) => double.Parse(text, CultureInfo.InvariantCulture);
}

/// <summary>Mire : 16 bandes verticales codent le numéro de l'image en binaire.</summary>
internal sealed unsafe class NumberedFrames : IFrameFiller
{
    public int Number { get; set; }

    public void CopyToTexture(nint texture, int arrayIndex) => throw new NotSupportedException();

    public void CopyToMemory(byte* luma, int lumaStride, byte* chroma, int chromaStride)
    {
        for (int y = 0; y < Bench.Height; y++)
            for (int x = 0; x < Bench.Width; x++)
                luma[y * lumaStride + x] = (byte)((Number >> x / 40 & 1) != 0 ? 220 : 30);
        for (int y = 0; y < Bench.Height / 2; y++) new Span<byte>(chroma + y * chromaStride, Bench.Width).Fill(128);
    }
}

internal sealed class EncodedSession : IDisposable
{
    public ReplayBuffer Buffer { get; } = new(new MemorySegmentStorage(), TimeSpan.FromSeconds(60));
    public List<(PacketHeader Header, byte[] Data)> Packets { get; } = [];
    public VideoEncoder Encoder { get; }
    public EpochInfo Epoch { get; }

    public EncodedSession(EncoderCandidate candidate, int frames)
    {
        Bench.Ready();
        var settings = new EncoderSettings
        {
            Width = Bench.Width, Height = Bench.Height, Fps = Bench.Fps,
            Bitrate = VideoFormat.Bitrate(Bench.Width, Bench.Height, Bench.Fps, VideoQuality.High, VideoCodec.H264),
        };
        Encoder = VideoEncoder.Open(candidate, settings, 0, (in PacketHeader h, ReadOnlySpan<byte> d) => Packets.Add((h, d.ToArray())));
        var filler = new NumberedFrames();
        for (int i = 0; i < frames; i++)
        {
            filler.Number = i;
            bool sent = Encoder.Encode(filler, i * 1500L, keyframe: i % 120 == 0);
            for (int retry = 0; !sent && retry < 200; retry++)
            {
                Thread.Sleep(5);
                sent = Encoder.Encode(filler, i * 1500L, keyframe: i % 120 == 0);
            }
            Assert.True(sent, $"Image {i} refusée");
        }
        Encoder.Flush();

        byte[] extra = Encoder.ExtraData;
        if (extra.Length == 0) extra = ParameterSets.Extract("h264", Packets[0].Data);
        Epoch = new EpochInfo
        {
            Id = Guid.NewGuid(), OriginTicks = 0, OriginUtc = new DateTime(2026, 12, 31, 20, 15, 30, 250, DateTimeKind.Utc),
            Game = "Élite : la revanche", Encoder = candidate.Label,
            Streams = [new StreamInfo { Kind = StreamKind.Video, Codec = "h264", Width = Bench.Width, Height = Bench.Height, Fps = Bench.Fps, ExtraData = extra }],
        };
        Buffer.BeginEpoch(Epoch);
        foreach (var (header, data) in Packets) Buffer.OnPacket(header, data);
    }

    public void Dispose() { Encoder.Dispose(); Buffer.Dispose(); }
}
