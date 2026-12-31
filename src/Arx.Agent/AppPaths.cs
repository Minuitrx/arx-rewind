namespace Arx.Agent;

/// <summary>Emplacements des données. Séparés du dossier d'installation, que chaque mise à jour remplace.</summary>
internal static class AppPaths
{
    private static readonly string Root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ArxRewind");

    public static string Settings => Path.Combine(Root, "reglages.json");
    public static string Logs => Path.Combine(Root, "journaux");
    public static string Buffer => Path.Combine(Root, "tampon");
    public static string Pending => Path.Combine(Root, "attente");
    public static string RescueClips => Path.Combine(Root, "clips de secours");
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
