using Arx.Core.Audio;
using Arx.Core.Clips;
using Arx.Core.Replay;
using Arx.Core.Util;

namespace Arx.Core.Tests;

public class AudioTests
{
    private static float[] Sine(int frames, double hertz, double amplitude, long offset = 0)
    {
        var data = new float[frames * 2];
        for (int i = 0; i < frames; i++)
            data[2 * i] = data[2 * i + 1] = (float)(amplitude * Math.Sin(2 * Math.PI * hertz * (i + offset) / AudioFormat.Rate));
        return data;
    }

    private static double Rms(ReadOnlySpan<float> data)
    {
        double sum = 0;
        foreach (float v in data) sum += v * v;
        return Math.Sqrt(sum / data.Length);
    }

    [Fact]
    public void Un_silence_non_livre_garde_la_suite_a_sa_place()
    {
        var timeline = new AudioTimeline();
        float[] block = new float[960];
        Array.Fill(block, 0.5f);
        timeline.Write(0, block);
        timeline.Write(24_000, block); // Windows n'a rien livré pendant une demi-seconde
        var output = new float[48_000];
        timeline.Read(0, output);
        Assert.Equal(0.5f, output[100]);
        Assert.Equal(0f, output[2 * 1000]);
        Assert.Equal(0f, output[^1]); // juste avant la reprise
        var next = new float[960];
        timeline.Read(24_000, next);
        Assert.All(next, v => Assert.Equal(0.5f, v));
    }

    [Theory]
    [InlineData(1.0002)]
    [InlineData(0.9998)]
    public void La_derive_d_une_carte_son_est_rattrapee_sans_coupure(double speed)
    {
        // Dix minutes d'une carte 200 ppm trop rapide ou trop lente : 5 760 échantillons d'écart sans correction.
        var timeline = new AudioTimeline();
        var block = new float[960];
        var sink = new float[960];
        long written = 0, read = 0;
        for (int i = 0; i < 60_000; i++)
        {
            timeline.Write((long)(written * speed), block);
            written += 480;
            if (written * speed - read > 4800)
            {
                timeline.Read(read, sink);
                read += 480;
            }
        }
        Assert.Equal(0, timeline.Breaks);
        Assert.InRange(timeline.Corrections, 5_500, 6_000);
    }

    [Fact]
    public void Des_horodatages_un_peu_irreguliers_ne_changent_rien()
    {
        var timeline = new AudioTimeline();
        var random = new Random(1);
        float[] source = Sine(48_000, 440, 0.5);
        for (int i = 0; i < 100; i++) timeline.Write(i * 480 + random.Next(-40, 40), source.AsSpan(i * 960, 960));
        var output = new float[2 * 40_000];
        timeline.Read(0, output);
        Assert.Equal(0, timeline.Corrections);
        double worst = 0;
        for (int i = 2; i < output.Length; i += 2) worst = Math.Max(worst, Math.Abs(output[i] - output[i - 2]));
        Assert.True(worst < 0.04, $"Saut de {worst}");
    }

    [Fact]
    public void Des_horodatages_tres_agites_ne_hachent_pas_le_son()
    {
        // PC saturé : l'heure annoncée saute parfois de 45 ms alors que le son est continu.
        var timeline = new AudioTimeline();
        var random = new Random(4);
        for (int i = 0; i < 300; i++)
            timeline.Write(i * 480L + (random.Next(6) == 0 ? random.Next(-2100, 2100) : 0), Sine(480, 440, 0.5, i * 480L));
        Assert.Equal(0, timeline.Breaks);
        var output = new float[48_000 * 2];
        timeline.Read(24_000, output);
        for (int i = 2; i < output.Length; i += 2) Assert.True(Math.Abs(output[i] - output[i - 2]) < 0.05, $"Craquement à {i / 2}");
    }

    [Fact]
    public void Une_petite_coupure_reelle_est_rattrapee()
    {
        var timeline = new AudioTimeline();
        float[] block = new float[960];
        for (int i = 0; i < 100; i++) timeline.Write(i * 480L, block);
        for (int i = 0; i < 100; i++) timeline.Write(48_000 + 2400 + i * 480L, block); // 50 ms de trou
        Assert.Equal(1, timeline.Breaks);
    }

    [Fact]
    public void Le_bruit_constant_baisse_et_la_voix_reste()
    {
        var reducer = new NoiseReducer();
        var random = new Random(3);
        const int seconds = 6;
        var clean = new float[AudioFormat.Rate * seconds * 2];
        var noisy = new float[clean.Length];
        for (int i = 0; i < clean.Length / 2; i++)
        {
            double t = i / (double)AudioFormat.Rate;
            bool speaking = t > 2 && t % 0.5 < 0.3; // syllabes de 0,3 s
            double voice = speaking ? 0.2 * Math.Sin(2 * Math.PI * 220 * t) + 0.1 * Math.Sin(2 * Math.PI * 660 * t) : 0;
            clean[2 * i] = clean[2 * i + 1] = (float)voice;
            noisy[2 * i] = noisy[2 * i + 1] = (float)(voice + (random.NextDouble() - 0.5) * 0.04);
        }
        var output = (float[])noisy.Clone();
        for (int i = 0; i < output.Length; i += 2048) reducer.Process(output.AsSpan(i, Math.Min(2048, output.Length - i)));

        int shift = NoiseReducer.Latency;
        double At(float[] data, double from, double to, int delay) =>
            Rms(data.AsSpan((int)(from * AudioFormat.Rate + delay) * 2, (int)((to - from) * AudioFormat.Rate) * 2));
        double noiseDrop = AudioMath.ToDecibels(At(noisy, 5.35, 5.48, 0)) - AudioMath.ToDecibels(At(output, 5.35, 5.48, shift));
        double voiceDrop = AudioMath.ToDecibels(At(clean, 5.05, 5.25, 0)) - AudioMath.ToDecibels(At(output, 5.05, 5.25, shift));
        Assert.True(noiseDrop > 9, $"Bruit réduit de {noiseDrop:0.0} dB seulement");
        Assert.InRange(voiceDrop, -1, 1.5);
    }

    [Fact]
    public void Appuyer_pour_parler_garde_le_debut_du_mot()
    {
        var gate = new TalkGate();
        long press = Clock.Seconds(10);
        gate.Update(press - Clock.Seconds(0.04), false);
        gate.Update(press, true);
        gate.Update(press + Clock.Seconds(1), true);
        gate.Update(press + Clock.Seconds(1.04), false);

        double Level(double from)
        {
            var block = new float[2048];
            Array.Fill(block, 1f);
            gate.Apply(press + Clock.Seconds(from), press + Clock.Seconds(from + 0.021), block);
            return block[^1];
        }
        Assert.Equal(0, Level(-1), 3);
        Assert.Equal(1, Level(-0.05), 3); // juste avant l'appui
        Assert.Equal(1, Level(0.5), 3);
        Assert.Equal(1, Level(1.2), 3);
        Assert.Equal(0, Level(1.6), 3);
    }

    [Fact]
    public void Le_melange_ne_sature_jamais()
    {
        float[] loud = Sine(4800, 100, 2.5);
        AudioMath.SoftLimit(loud);
        Assert.True(AudioMath.Peak(loud) <= 1f);
        float[] quiet = Sine(4800, 100, 0.7), copy = (float[])quiet.Clone();
        AudioMath.SoftLimit(quiet);
        Assert.Equal(copy, quiet);
    }

    [Fact]
    public void Un_clip_contient_le_son_jusqu_a_l_appui_meme_en_retard()
    {
        // Le son arrive 300 ms après l'image, comme dans la vraie capture.
        using var buffer = new ReplayBuffer(new MemorySegmentStorage(), TimeSpan.FromSeconds(30));
        var epoch = Fake.Epoch() with
        {
            Streams = [.. Fake.Epoch().Streams, new StreamInfo { Kind = StreamKind.Audio, Codec = "aac", SampleRate = 48000, Channels = 2, Role = AudioRole.Mix }],
        };
        buffer.BeginEpoch(epoch);
        long audio = 0;
        for (int frame = 0; frame < 60 * 13; frame++)
        {
            buffer.OnPacket(Fake.Header(frame, 100), Fake.Payload(frame, 100));
            while (audio + 1920 <= frame * 1500L - 27_000)
            {
                buffer.OnPacket(new PacketHeader(1, PacketFlags.None, audio, audio, 1920, 8), Fake.Payload((int)(audio / 1920), 8));
                audio += 1920;
            }
        }

        // Fin du clip juste avant une image clé : son dernier son est rangé dans le segment suivant.
        long from = Clock.Seconds(5), to = Clock.Seconds(11.99);
        Assert.True(buffer.WaitUntil(to, TimeSpan.Zero));
        Assert.False(buffer.WaitUntil(Clock.Seconds(12.9), TimeSpan.Zero)); // l'image y est, pas encore le son
        using var lease = buffer.Lease(from, to);
        var packets = ClipReader.Open(Assert.Single(lease.Slices), from, to)!.Packets.ToList();
        var sound = packets.Where(p => p.Header.Stream == 1).Select(p => p.Header.Pts).ToList();
        Assert.InRange(sound[0], 0, 1919);
        Assert.InRange(sound[^1], (long)(7.99 * 90_000) - 1920, (long)(7.99 * 90_000));
        Assert.All(sound.Zip(sound.Skip(1)), p => Assert.Equal(1920, p.Second - p.First));
        Assert.InRange(packets.Count(p => p.Header.Stream == 0), 479, 480);
    }
}
