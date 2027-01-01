using Arx.Core.Library;
using Arx.Core.Replay;
using Arx.Core.Shield;
using Arx.Core.Speech;

namespace Arx.Core.Editing;

public enum FrameShape { Original, Vertical, Square }
public enum FrameFill { Crop, Blur }

/// <summary>Zone rendue illisible. Position dans l'image d'origine, instants dans le fichier d'origine.</summary>
public sealed record EditMask(Box Box, double Start, double End);

/// <summary>Un morceau de clip gardé dans le montage.</summary>
public sealed record EditPart
{
    public required string Path { get; init; }
    public required MediaInfo Media { get; init; }
    public required double In { get; init; }
    public required double Out { get; init; }

    /// <summary>1 : vitesse normale. 0,5 : ralenti deux fois.</summary>
    public double Speed { get; init; } = 1;

    public IReadOnlyList<EditMask> Masks { get; init; } = [];

    /// <summary>Ce qui s'y dit, à afficher en sous-titres. Instants dans le fichier d'origine.</summary>
    public IReadOnlyList<SpokenWord> Words { get; init; } = [];

    /// <summary>Les autres points de vue sur la même action.</summary>
    public IReadOnlyList<EditAngle> Angles { get; init; } = [];
    public EditView View { get; init; } = new();

    public double Seconds => (Out - In) / Speed;

    /// <summary>Caméras qui ont filmé une partie au moins de ce morceau. La première est le clip lui-même.</summary>
    public IReadOnlyList<int> Cameras => [0, .. Enumerable.Range(1, Angles.Count).Where(i => Angles[i - 1] is var a && Math.Min(Out + a.Offset, a.Media.Seconds) - Math.Max(In + a.Offset, 0) > 0.2)];

    /// <summary>Caméras visibles avec la vue choisie.</summary>
    public IReadOnlyList<int> Visible => View.Layout == ViewLayout.Single ? [Cameras.Contains(View.Main) ? View.Main : 0] : Cameras;

    /// <summary>Les zones cachées qui tombent dans la partie gardée.</summary>
    public IEnumerable<EditMask> ActiveMasks => Masks.Where(m => m.Start < Out && m.End > In);

    /// <summary>Les mots dont la plus grande partie est gardée.</summary>
    public IEnumerable<SpokenWord> ActiveWords => Words.Where(w => (w.Start + w.End) / 2 is var middle && middle >= In && middle < Out);
}

/// <summary>Image transparente posée sur la vidéo, de la taille de la sortie. Sert aux textes.</summary>
public sealed record EditOverlay(string Path, double Start, double End);

/// <param name="Start">Instant de la musique entendu au début du montage.</param>
public sealed record EditMusic(string Path, double Start, double Volume);

/// <summary>Un montage complet. L'aperçu et l'export utilisent exactement la même description.</summary>
public sealed record EditProject
{
    public required IReadOnlyList<EditPart> Parts { get; init; }

    /// <summary>Volume de chaque piste. 1 : inchangé, 0 : coupée.</summary>
    public IReadOnlyDictionary<AudioRole, double> Volumes { get; init; } = new Dictionary<AudioRole, double>();
    public FrameShape Shape { get; init; }
    public FrameFill Fill { get; init; }

    /// <summary>Position du cadre dans l'image, de 0 (gauche) à 1 (droite).</summary>
    public double CropX { get; init; } = 0.5;
    public IReadOnlyList<EditOverlay> Overlays { get; init; } = [];

    public EditMusic? Music { get; init; }

    /// <summary>Dossier de travail des sous-titres. Il contient leur police, et reçoit le script.</summary>
    public string? SubtitleFolder { get; init; }

    public bool HasSubtitles => SubtitleFolder is not null && Parts.Any(p => p.ActiveWords.Any());

    public double Seconds => Parts.Sum(p => p.Seconds);

    public double VolumeOf(AudioRole role) => Volumes.TryGetValue(role, out double volume) ? volume : 1;

    public (int Width, int Height) OutputSize
    {
        get
        {
            var media = Parts[0].Media;
            int side = Math.Min(media.Width, media.Height);
            return Shape switch
            {
                FrameShape.Vertical => side >= 1000 ? (1080, 1920) : (720, 1280),
                FrameShape.Square => side >= 1000 ? (1080, 1080) : (720, 720),
                _ => (media.Width & ~1, media.Height & ~1),
            };
        }
    }

    /// <summary>
    /// Vrai si le résultat peut être obtenu en recopiant les images telles quelles : aucune perte,
    /// et quelques dixièmes de seconde de travail.
    /// </summary>
    public bool CanCopy
    {
        get
        {
            if (Parts.Count != 1 || Music is not null || Shape != FrameShape.Original || Overlays.Count > 0 || HasSubtitles || Parts[0].Speed != 1 || Parts[0].Visible is not [0] || Parts[0].ActiveMasks.Any()) return false;
            return Volumes.All(v => Math.Abs(v.Value - 1) < 0.001 || Parts[0].Media.Audio.All(t => t.Role != v.Key));
        }
    }

    public EditProject Validated()
    {
        if (Parts.Count == 0) throw new ArgumentException("Le montage est vide.");
        foreach (var part in Parts)
        {
            if (!(part.Out - part.In >= 0.05)) throw new ArgumentException("Un morceau est trop court.");
            if (part.Speed is < 0.1 or > 8) throw new ArgumentException("Vitesse hors limites.");
        }
        return this;
    }
}
