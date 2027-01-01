namespace Arx.Core.Voice;

public enum VoiceAction { Clip = 1, Mark, DeleteLast, Yes, No }

/// <param name="Seconds">Durée demandée, ou 0 pour celle des réglages.</param>
public readonly record struct VoiceCommand(VoiceAction Action, int Seconds = 0)
{
    private const int Shift = 8;

    /// <summary>Forme compacte pour voyager dans un message de fenêtre.</summary>
    public nuint Pack() => (nuint)((uint)Action | (uint)Seconds << Shift);

    /// <summary>Nul si la valeur n'a pas pu être produite par <see cref="Pack"/>.</summary>
    public static VoiceCommand? Unpack(nuint value)
    {
        var action = (VoiceAction)(value & 0xFF);
        ulong seconds = (ulong)value >> Shift;
        return Enum.IsDefined(action) && seconds <= Config.Settings.MaxBufferSeconds ? new VoiceCommand(action, (int)seconds) : null;
    }
}
