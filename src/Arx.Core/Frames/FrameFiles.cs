using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Arx.Core.Util;

namespace Arx.Core.Frames;

/// <summary>
/// Images d'une partie en cours, écrites au fil de l'eau sur le disque : 16 octets chacune, soit environ
/// 14 Mo par heure à 240 images par seconde. Rien ne s'accumule en mémoire.
/// </summary>
public sealed class FrameLog : IDisposable
{
    private const int Size = 16, Loose = 4096;
    private readonly FileStream _file;
    private readonly Lock _gate = new();
    private long _count, _newest;

    public FrameLog(string path)
    {
        Path = path;
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        _file = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.Read | FileShare.Delete, 16384);
    }

    public string Path { get; }

    /// <summary>Instant de la dernière image reçue.</summary>
    public long Newest => Volatile.Read(ref _newest);
    public long Count => Volatile.Read(ref _count);

    public void Add(Frame frame)
    {
        lock (_gate)
        {
            _file.Write(MemoryMarshal.AsBytes(new ReadOnlySpan<Frame>(in frame)));
            _count++;
            if (frame.Ticks > _newest) _newest = frame.Ticks;
        }
    }

    /// <summary>Les images entre deux instants. Elles arrivent presque dans l'ordre : on cherche avec une marge.</summary>
    public List<Frame> Between(long from, long to)
    {
        var found = new List<Frame>();
        lock (_gate)
        {
            _file.Flush();
            long low = 0, high = _count;
            while (low < high)
            {
                long middle = (low + high) / 2;
                if (At(middle).Ticks < from) low = middle + 1;
                else high = middle;
            }
            var block = new Frame[1024];
            _file.Position = Math.Max(0, low - Loose) * Size;
            for (long left = _count - Math.Max(0, low - Loose), past = 0; left > 0 && past < Loose;)
            {
                int read = (int)Math.Min(left, block.Length);
                _file.ReadExactly(MemoryMarshal.AsBytes(block.AsSpan(0, read)));
                left -= read;
                foreach (var frame in block.AsSpan(0, read))
                    if (frame.Ticks > to) past++;
                    else if (frame.Ticks >= from) found.Add(frame);
            }
            _file.Position = _count * Size;
        }
        return found;
    }

    private Frame At(long index)
    {
        Frame frame = default;
        _file.Position = index * Size;
        _file.ReadExactly(MemoryMarshal.AsBytes(new Span<Frame>(ref frame)));
        return frame;
    }

    public void Dispose()
    {
        lock (_gate) _file.Dispose();
        try { File.Delete(Path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("fluidité", e.Message); }
    }
}

/// <summary>La mesure de chaque clip, dans son propre petit fichier. L'agent écrit, l'interface lit.</summary>
public sealed class FrameStore(string folder)
{
    private static ReadOnlySpan<byte> Mark => "ARXFPS1\n"u8;

    private string PathOf(string key) => Path.Combine(folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..24] + ".fps");

    public void Save(string key, FrameTrack track)
    {
        Directory.CreateDirectory(folder);
        string path = PathOf(key), temporary = path + ".tmp";
        using (var file = File.Create(temporary))
        {
            file.Write(Mark);
            file.Write(MemoryMarshal.AsBytes(track.Times.AsSpan()));
            file.Write(MemoryMarshal.AsBytes(track.Milliseconds.AsSpan()));
        }
        File.Move(temporary, path, overwrite: true);
    }

    public FrameTrack? Get(string key)
    {
        try
        {
            string path = PathOf(key);
            if (!File.Exists(path)) return null;
            byte[] bytes = File.ReadAllBytes(path);
            if (!bytes.AsSpan().StartsWith(Mark) || (bytes.Length - Mark.Length) % 8 != 0) throw new InvalidDataException("format inconnu");
            var values = MemoryMarshal.Cast<byte, float>(bytes.AsSpan(Mark.Length));
            return values.Length == 0 ? null : new FrameTrack(values[..(values.Length / 2)].ToArray(), values[(values.Length / 2)..].ToArray());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Warn("fluidité", $"Mesure illisible : {e.Message}");
            return null;
        }
    }

    public void Forget(string key) => Delete(PathOf(key));

    /// <summary>Un clip supprimé ne laisse pas sa mesure. Les plus récentes restent : leur clip s'écrit peut-être encore.</summary>
    public void Keep(IEnumerable<string> keys)
    {
        if (!Directory.Exists(folder)) return;
        var kept = keys.Select(PathOf).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (string path in Directory.EnumerateFiles(folder, "*.fps"))
            if (!kept.Contains(path) && File.GetLastWriteTimeUtc(path) < DateTime.UtcNow.AddMinutes(-10)) Delete(path);
    }

    private static void Delete(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("fluidité", e.Message); }
    }
}
