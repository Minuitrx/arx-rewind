using System.Globalization;
using Arx.Core.Audio;
using Arx.Core.Clips;
using Arx.Core.Replay;
using Arx.Core.Util;

namespace Arx.Media.Tests;

public class AudioClipTests
{
    [Fact]
    public void Un_clip_coupe_garde_ses_pistes_et_leur_synchro()
    {
        using var session = new EncodedSession(EncoderCatalog.Plan(Arx.Core.Config.VideoCodec.H264, Arx.Core.Config.EncoderChoice.Software, 0).Single(c => c.Name == "libopenh264"), 60 * 12);
        using var buffer = new ReplayBuffer(new MemorySegmentStorage(), TimeSpan.FromSeconds(60));

        // Mixage : bip de 50 ms à chaque seconde entière. Jeu : 440 Hz continu.
        var sound = new List<(PacketHeader Header, byte[] Data)>();
        AudioRole[] roles = [AudioRole.Mix, AudioRole.Game];
        var streams = new List<StreamInfo>(session.Epoch.Streams);
        for (int track = 0; track < roles.Length; track++)
        {
            using var encoder = new AudioEncoder((byte)(track + 1), 160_000, (in PacketHeader h, ReadOnlySpan<byte> d) => sound.Add((h, d.ToArray())));
            streams.Add(new StreamInfo { Kind = StreamKind.Audio, Codec = "aac", SampleRate = 48000, Channels = 2, Role = roles[track], ExtraData = encoder.ExtraData });
            var block = new float[2048];
            for (long start = 0; start < 12 * 48000; start += 1024)
            {
                for (int i = 0; i < 1024; i++)
                {
                    long n = start + i;
                    double value = track == 0 ? (n % 48000 < 2400 ? 0.6 * Math.Sin(2 * Math.PI * 1000 * n / 48000) : 0) : 0.3 * Math.Sin(2 * Math.PI * 440 * n / 48000);
                    block[2 * i] = block[2 * i + 1] = (float)value;
                }
                encoder.Encode(block, start);
            }
            encoder.Flush();
        }

        buffer.BeginEpoch(session.Epoch with { Streams = [.. streams] });
        foreach (var (header, data) in session.Packets.Concat(sound).OrderBy(p => p.Header.Dts + (p.Header.Stream > 0 ? 18_000 : 0))) buffer.OnPacket(header, data);

        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.mp4"), raw = path + ".f32";
        try
        {
            long from = Clock.Seconds(5), to = Clock.Seconds(11);
            using (var lease = buffer.Lease(from, to)) new Mp4ClipWriter().Write(ClipReader.Open(lease.Slices.Single(), from, to)!, path);

            Assert.Equal(Enumerable.Range(240, 420), Bench.DecodeNumbers(path));
            string facts = Bench.Run("ffprobe", "-v", "error", "-show_entries", "stream=codec_type:stream_disposition=default:stream_tags=handler_name", "-of", "csv=p=0", path);
            Assert.Contains("audio,1,arx-mix", facts);
            Assert.Contains("audio,0,arx-game", facts);

            // Le clip démarre à l'image de t = 4 s : les bips doivent tomber sur chaque seconde.
            Bench.Run("ffmpeg", "-v", "error", "-y", "-i", path, "-map", "0:a:0", "-af", "aresample=async=1:first_pts=0", "-ac", "1", "-f", "f32le", raw);
            byte[] bytes = File.ReadAllBytes(raw);
            var samples = new float[bytes.Length / 4];
            System.Buffer.BlockCopy(bytes, 0, samples, 0, samples.Length * 4);
            for (int second = 1; second < 7; second++)
            {
                int first = Array.FindIndex(samples, second * 48000 - 12000, v => Math.Abs(v) > 0.3f);
                Assert.True(Math.Abs(first - second * 48000) < 240, string.Create(CultureInfo.InvariantCulture, $"Bip {second} décalé de {(first - second * 48000) / 48.0:0.0} ms"));
            }
        }
        finally { File.Delete(path); File.Delete(raw); }
    }
}
