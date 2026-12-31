using System.Text.Json.Serialization;

namespace Arx.Core.Replay;

public enum StreamKind { Video, Audio }

public sealed record StreamInfo
{
    public required StreamKind Kind { get; init; }
    public required string Codec { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public int Fps { get; init; }
    public int SampleRate { get; init; }
    public int Channels { get; init; }

    /// <summary>Contenu d'une piste audio. Nul pour la vidéo.</summary>
    public AudioRole? Role { get; init; }
    public byte[] ExtraData { get; init; } = [];
}

/// <summary>
/// Pistes d'un clip. Le mixage vient en premier : c'est la seule piste que lisent Discord, les
/// navigateurs et la plupart des lecteurs.
/// </summary>
public enum AudioRole { Mix, Game, Microphone, Chat }

/// <summary>
/// Une époque est une suite continue de paquets aux paramètres identiques. Tout redémarrage de
/// l'encodeur en ouvre une nouvelle : deux époques ne peuvent pas être collées sans ré-encodage.
/// </summary>
public sealed record EpochInfo
{
    public required Guid Id { get; init; }

    /// <summary>Instant du temps média zéro, dans l'horloge <see cref="Util.Clock"/>.</summary>
    public required long OriginTicks { get; init; }

    public required DateTime OriginUtc { get; init; }
    public required string Game { get; init; }
    public required string Encoder { get; init; }
    public required StreamInfo[] Streams { get; init; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(EpochInfo))]
internal sealed partial class ReplayJson : JsonSerializerContext;
