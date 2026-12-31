using System.Runtime.InteropServices;

namespace Arx.Windows.Shell;

public enum Cue { Pressed, Saved, Problem }

/// <summary>Trois sons courts calculés au premier usage. Aucun fichier audio à livrer.</summary>
public static unsafe class Sounds
{
    private const int Rate = 44_100;
    private const uint Memory = 0x4, Async = 0x1, NoDefault = 0x2;
    private static readonly Dictionary<Cue, nint> Ready = [];
    private static readonly Lock Gate = new();

    public static void Play(Cue cue)
    {
        lock (Gate)
        {
            if (!Ready.TryGetValue(cue, out nint sound)) Ready[cue] = sound = Build(cue);
            NativeMethods.PlaySoundW((void*)sound, 0, Memory | Async | NoDefault);
        }
    }

    private static nint Build(Cue cue)
    {
        (double Frequency, double Start, double Decay, double Level)[] notes = cue switch
        {
            Cue.Pressed => [(1318.5, 0, 0.035, 0.20)],
            Cue.Saved => [(880, 0, 0.05, 0.15), (1318.5, 0.075, 0.09, 0.17)],
            _ => [(415.3, 0, 0.07, 0.20), (311.1, 0.11, 0.12, 0.20)],
        };
        int samples = (int)(Rate * (notes[^1].Start + notes[^1].Decay * 5));
        int bytes = samples * 2;
        byte* wave = (byte*)NativeMemory.AllocZeroed((nuint)(44 + bytes)); // gardé jusqu'à la fin : lecture asynchrone
        var header = new Span<byte>(wave, 44);
        "RIFF"u8.CopyTo(header);
        BitConverter.TryWriteBytes(header[4..], 36 + bytes);
        "WAVEfmt "u8.CopyTo(header[8..]);
        BitConverter.TryWriteBytes(header[16..], 16);
        BitConverter.TryWriteBytes(header[20..], (short)1);
        BitConverter.TryWriteBytes(header[22..], (short)1);
        BitConverter.TryWriteBytes(header[24..], Rate);
        BitConverter.TryWriteBytes(header[28..], Rate * 2);
        BitConverter.TryWriteBytes(header[32..], (short)2);
        BitConverter.TryWriteBytes(header[34..], (short)16);
        "data"u8.CopyTo(header[36..]);
        BitConverter.TryWriteBytes(header[40..], bytes);

        short* data = (short*)(wave + 44);
        for (int i = 0; i < samples; i++)
        {
            double time = (double)i / Rate, value = 0;
            foreach (var note in notes)
            {
                double t = time - note.Start;
                if (t < 0) continue;
                double attack = Math.Min(1, t / 0.004);
                double phase = 2 * Math.PI * note.Frequency * t;
                value += note.Level * attack * Math.Exp(-t / note.Decay) * (Math.Sin(phase) + 0.18 * Math.Sin(phase * 2));
            }
            data[i] = (short)(Math.Clamp(value, -1, 1) * short.MaxValue);
        }
        return (nint)wave;
    }
}
