namespace Arx.Core.Config;

/// <summary>Emplacements des données. Séparés du dossier d'installation, que chaque mise à jour remplace.</summary>
public static class AppPaths
{
    private static readonly string Root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ArxRewind");

    public static string Settings => Path.Combine(Root, "reglages.json");
    public static string Logs => Path.Combine(Root, "journaux");
    public static string Buffer => Path.Combine(Root, "tampon");
    public static string Pending => Path.Combine(Root, "attente");
    public static string RescueClips => Path.Combine(Root, "clips de secours");
    public static string Library => Path.Combine(Root, "bibliotheque.json");
    public static string Marks => Path.Combine(Root, "reperes.json");
    public static string Thumbnails => Path.Combine(Root, "miniatures");
    public static string Work => Path.Combine(Root, "travail");
    public static string Transcripts => Path.Combine(Root, "paroles");
    public static string SpeechModel => Path.Combine(Root, "modele-parole");
    public static string Subtitles => Path.Combine(Root, "sous-titres");
    public static string Frames => Path.Combine(Root, "fluidite");
    public static string LiveFrames => Path.Combine(Root, "fluidite-en-cours");
    public static string UpdateState => Path.Combine(Root, "maj.txt");

    public static string DefaultClips
    {
        get
        {
            string videos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
            if (videos.Length == 0) videos = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(videos, "ARX REWIND");
        }
    }

    public static string Desktop => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    public static string Profile => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
}
