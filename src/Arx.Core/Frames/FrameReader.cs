using System.Buffers.Text;
using System.Runtime.InteropServices;
using Arx.Core.Util;

namespace Arx.Core.Frames;

/// <summary>Une image présentée par le jeu.</summary>
/// <param name="Ticks">Instant, sur l'horloge du PC.</param>
/// <param name="Milliseconds">Temps écoulé depuis l'image précédente.</param>
/// <param name="Chain">Surface d'affichage : un jeu peut en avoir plusieurs.</param>
[StructLayout(LayoutKind.Sequential, Pack = 8)]
public readonly record struct Frame(long Ticks, float Milliseconds, int Chain);

/// <summary>
/// Lit la sortie de PresentMon au fil de l'eau, sans créer d'objet par ligne. Les colonnes se comptent
/// depuis la fin : le nom du jeu, en premier, peut contenir une virgule.
/// </summary>
public sealed class FrameReader
{
    private readonly byte[] _rest = new byte[4096];
    private int _kept, _fromEnd = -1, _timeFromEnd = -1, _chainFromEnd = -1;
    private bool _tooLong;

    public bool HasHeader => _fromEnd >= 0;

    public void Read(ReadOnlySpan<byte> bytes, Action<Frame> found)
    {
        while (bytes.IndexOf((byte)'\n') is var end && end >= 0)
        {
            var piece = bytes[..end];
            bytes = bytes[(end + 1)..];
            if (_kept == 0 && !_tooLong) Line(piece, found);
            else if (Keep(piece)) Line(_rest.AsSpan(0, _kept), found);
            _kept = 0;
            _tooLong = false;
        }
        Keep(bytes);
    }

    private bool Keep(ReadOnlySpan<byte> piece)
    {
        if (_tooLong || _kept + piece.Length > _rest.Length) return !(_tooLong = true);
        piece.CopyTo(_rest.AsSpan(_kept));
        _kept += piece.Length;
        return true;
    }

    private void Line(ReadOnlySpan<byte> line, Action<Frame> found)
    {
        line = line.TrimEnd((byte)'\r');
        if (!HasHeader)
        {
            string[] names = System.Text.Encoding.UTF8.GetString(line).Split(',');
            int between = Array.IndexOf(names, "msBetweenPresents"), time = Array.IndexOf(names, "QPCTime"), chain = Array.IndexOf(names, "SwapChainAddress");
            if (between < 0 || time < 0 || chain < 0) return;
            (_fromEnd, _timeFromEnd, _chainFromEnd) = (names.Length - 1 - between, names.Length - 1 - time, names.Length - 1 - chain);
            return;
        }
        if (!Utf8Parser.TryParse(Column(line, _timeFromEnd), out long qpc, out _) || !Utf8Parser.TryParse(Column(line, _fromEnd), out double ms, out _)) return;
        // La toute première image n'a pas de précédente.
        if (ms <= 0 || ms > 600_000) return;
        var hash = new HashCode();
        hash.AddBytes(Column(line, _chainFromEnd));
        found(new Frame(Clock.FromStopwatch(qpc), (float)ms, hash.ToHashCode()));
    }

    private static ReadOnlySpan<byte> Column(ReadOnlySpan<byte> line, int fromEnd)
    {
        for (; fromEnd > 0; fromEnd--)
        {
            int comma = line.LastIndexOf((byte)',');
            if (comma < 0) return default;
            line = line[..comma];
        }
        return line[(line.LastIndexOf((byte)',') + 1)..];
    }
}
