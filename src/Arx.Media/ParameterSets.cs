namespace Arx.Media;

/// <summary>
/// Retrouve les en-têtes de décodage dans une image clé, pour les encodeurs qui ne les annoncent pas à l'ouverture.
/// </summary>
public static class ParameterSets
{
    public static byte[] Extract(string codec, ReadOnlySpan<byte> annexB)
    {
        var result = new List<byte>();
        int position = NextStartCode(annexB, 0, out int start);
        while (position >= 0)
        {
            int next = NextStartCode(annexB, start, out int nextStart);
            int end = next < 0 ? annexB.Length : next;
            if (start < end && IsParameterSet(codec, annexB[start]))
            {
                result.AddRange([0, 0, 0, 1]);
                result.AddRange(annexB[start..end]);
            }
            position = next;
            start = nextStart;
        }
        return [.. result];
    }

    private static bool IsParameterSet(string codec, byte header) => codec switch
    {
        "h264" => (header & 0x1F) is 7 or 8,
        "hevc" => ((header >> 1) & 0x3F) is 32 or 33 or 34,
        _ => false,
    };

    private static int NextStartCode(ReadOnlySpan<byte> data, int from, out int payload)
    {
        for (int i = from; i + 3 <= data.Length; i++)
        {
            if (data[i] != 0 || data[i + 1] != 0 || data[i + 2] != 1) continue;
            payload = i + 3;
            return i > from && data[i - 1] == 0 ? i - 1 : i;
        }
        payload = data.Length;
        return -1;
    }
}
