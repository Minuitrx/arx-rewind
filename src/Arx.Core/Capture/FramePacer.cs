namespace Arx.Core.Capture;

/// <summary>
/// Cadence d'images régulière sans dérive : chaque image a une place fixe sur une grille.
/// En cas de retard, les places manquées sont sautées au lieu d'être rattrapées en rafale.
/// </summary>
public sealed class FramePacer
{
    private readonly long _origin;
    private readonly int _fps;
    private long _index = -1;

    public FramePacer(long originTicks, int fps)
    {
        _origin = originTicks;
        _fps = fps;
    }

    public long Skipped { get; private set; }

    public long NextDueTicks => TicksAt(_index + 1);

    private long TicksAt(long index) => _origin + index * 10_000_000 / _fps;

    /// <summary>Prend la place correspondant à maintenant. À appeler une fois l'échéance atteinte.</summary>
    public long Advance(long nowTicks)
    {
        long expected = _index + 1;
        long actual = Math.Max(expected, (nowTicks - _origin) * _fps / 10_000_000);
        Skipped += actual - expected;
        _index = actual;
        return actual;
    }

    /// <summary>Recale sur maintenant après une pause voulue, sans compter d'images sautées.</summary>
    public void Resync(long nowTicks) => _index = Math.Max(_index, (nowTicks - _origin) * _fps / 10_000_000 - 1);

    /// <summary>Temps média (90 kHz) d'une place.</summary>
    public long PtsOf(long index) => index * Util.MediaTime.Rate / _fps;
}
