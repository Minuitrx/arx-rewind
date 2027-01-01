using System.Buffers.Binary;

namespace Arx.Core.Audio;

/// <summary>Lecture d'un fichier WAV 16 bits, pour rejouer un enregistrement dans la commande vocale.</summary>
public static class WavFile
{
    public static float[] ReadMono(string path, out int rate)
    {
        ReadOnlySpan<byte> bytes = File.ReadAllBytes(path);
        if (bytes.Length < 12 || !bytes[..4].SequenceEqual("RIFF"u8) || !bytes[8..12].SequenceEqual("WAVE"u8)) throw new InvalidDataException("Ce n'est pas un fichier WAV.");
        int channels = 0;
        rate = 0;
        for (int at = 12; at + 8 <= bytes.Length;)
        {
            var name = bytes.Slice(at, 4);
            int size = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(bytes[(at + 4)..]), (uint)(bytes.Length - at - 8));
            var body = bytes.Slice(at + 8, size);
            if (name.SequenceEqual("fmt "u8) && size >= 16)
            {
                channels = BinaryPrimitives.ReadInt16LittleEndian(body[2..]);
                rate = BinaryPrimitives.ReadInt32LittleEndian(body[4..]);
                if (BinaryPrimitives.ReadInt16LittleEndian(body[14..]) != 16 || channels < 1 || rate < 8000) throw new InvalidDataException("Format WAV non pris en charge.");
            }
            else if (name.SequenceEqual("data"u8) && channels > 0)
            {
                var mono = new float[size / (2 * channels)];
                for (int i = 0; i < mono.Length; i++)
                {
                    float sum = 0;
                    for (int c = 0; c < channels; c++) sum += BinaryPrimitives.ReadInt16LittleEndian(body[((i * channels + c) * 2)..]);
                    mono[i] = sum / (32768f * channels);
                }
                return mono;
            }
            at += 8 + size + (size & 1);
        }
        throw new InvalidDataException("Fichier WAV sans son.");
    }
}
