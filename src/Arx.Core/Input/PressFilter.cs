namespace Arx.Core.Input;

public enum PressSource { Registered, Raw }

/// <summary>
/// Réunit les deux écoutes du clavier. Chaque appui physique peut arriver une fois par source : la
/// seconde annonce est reconnue comme l'écho de la première, jamais comme un nouvel appui.
/// Deux appuis réels, même très rapprochés, arrivent deux fois par la même source et comptent double.
/// </summary>
public sealed class PressFilter(long echoWindowMs = 250)
{
    private readonly record struct Pending(HotkeyAction Action, PressSource Source, long TimeMs);

    private readonly List<Pending> _unmatched = [];

    /// <summary>Vrai si l'annonce correspond à un nouvel appui.</summary>
    public bool Accept(HotkeyAction action, PressSource source, long timeMs)
    {
        _unmatched.RemoveAll(p => timeMs - p.TimeMs > echoWindowMs);
        int echo = _unmatched.FindIndex(p => p.Action == action && p.Source != source);
        if (echo >= 0)
        {
            _unmatched.RemoveAt(echo);
            return false;
        }
        _unmatched.Add(new Pending(action, source, timeMs));
        return true;
    }
}

/// <summary>
/// Suit l'état des touches reçues par Raw Input et ignore la répétition automatique. Un relâchement
/// manqué (bureau sécurisé, fenêtre élevée) ne bloque pas la touche : après un silence, un nouvel
/// enfoncement est accepté.
/// </summary>
public sealed class KeyTracker(long repeatGapMs = 1100)
{
    private readonly long[] _lastDown = new long[256];

    /// <summary>Vrai pour un enfoncement réel, faux pour une répétition.</summary>
    public bool OnDown(int key, long timeMs)
    {
        if (key is < 0 or > 255) return false;
        long previous = _lastDown[key];
        _lastDown[key] = Math.Max(1, timeMs);
        return previous == 0 || timeMs - previous > repeatGapMs;
    }

    public void OnUp(int key)
    {
        if (key is >= 0 and <= 255) _lastDown[key] = 0;
    }
}
