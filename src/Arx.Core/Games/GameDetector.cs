using Arx.Core.Config;

namespace Arx.Core.Games;

public enum GameEvidence { UserList, Catalog, Library, WindowsList }

public sealed record DetectedGame(string Name, string ExePath, GameEvidence Evidence);

/// <summary>Renseignements sur les jeux installés, lus dans Windows. Séparés pour être testables.</summary>
public interface IGameHints
{
    /// <summary>Vrai si Windows (Game Bar) a déjà classé cet exécutable comme un jeu.</summary>
    bool IsKnownToWindows(string exePath);

    /// <summary>Nom du produit inscrit dans l'exécutable, s'il existe.</summary>
    string? ProductName(string exePath);

    /// <summary>Contenu des fichiers appmanifest_*.acf d'un dossier steamapps.</summary>
    IEnumerable<string> ReadSteamManifests(string steamAppsFolder);
}

/// <summary>
/// Décide si le programme au premier plan est un jeu, à partir de son chemin uniquement.
/// Rien n'est lu dans la mémoire du jeu.
/// </summary>
public sealed class GameDetector(IGameHints hints)
{
    private readonly Dictionary<string, string> _names = new(StringComparer.OrdinalIgnoreCase);

    public DetectedGame? Identify(string exePath, Settings settings)
    {
        string exe = FileName(exePath);
        if (exe.Length == 0) return null;
        if (settings.IgnoredGames.Contains(exe, StringComparer.OrdinalIgnoreCase)) return null;

        var custom = settings.CustomGames.FirstOrDefault(g => string.Equals(g.Exe, exe, StringComparison.OrdinalIgnoreCase));
        if (custom is not null) return new DetectedGame(custom.Name, exePath, GameEvidence.UserList);
        if (GameCatalog.NeverGames.Contains(exe)) return null;
        if (GameCatalog.Known.TryGetValue(exe, out string? known)) return new DetectedGame(known, exePath, GameEvidence.Catalog);

        foreach (string marker in GameCatalog.LibraryMarkers)
        {
            int index = exePath.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (index < 0) continue;
            string folder = FirstFolder(exePath, index + marker.Length);
            if (folder.Length == 0) continue;
            return new DetectedGame(LibraryName(exePath, marker, index, folder), exePath, GameEvidence.Library);
        }

        return hints.IsKnownToWindows(exePath)
            ? new DetectedGame(Cached(exePath, () => CleanName(hints.ProductName(exePath)) ?? Stem(exe)), exePath, GameEvidence.WindowsList)
            : null;
    }

    private string LibraryName(string exePath, string marker, int markerIndex, string folder)
    {
        return Cached(exePath, () =>
        {
            if (marker.StartsWith(@"\steamapps", StringComparison.Ordinal))
            {
                string steamApps = exePath[..(markerIndex + @"\steamapps".Length)];
                foreach (string manifest in hints.ReadSteamManifests(steamApps))
                {
                    var values = SteamManifest.Parse(manifest);
                    if (string.Equals(values.InstallDir, folder, StringComparison.OrdinalIgnoreCase) && CleanName(values.Name) is { } name)
                        return name;
                }
            }
            return folder;
        });
    }

    private string Cached(string exePath, Func<string> resolve)
    {
        if (_names.TryGetValue(exePath, out string? name)) return name;
        return _names[exePath] = resolve();
    }

    private static string? CleanName(string? name)
    {
        string clean = Clips.ClipNaming.Sanitize(name ?? "", "");
        return clean.Length >= 2 ? clean : null;
    }

    private static string FirstFolder(string path, int start)
    {
        int end = path.IndexOf('\\', start);
        return end < 0 ? "" : path[start..end];
    }

    private static string FileName(string path) => path[(path.LastIndexOf('\\') + 1)..];

    private static string Stem(string exe) => exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? exe[..^4] : exe;
}

/// <summary>Lit le nom et le dossier d'un jeu dans un fichier appmanifest de Steam.</summary>
public static class SteamManifest
{
    public static (string? Name, string? InstallDir) Parse(string text)
    {
        string? name = null, folder = null;
        foreach (string line in text.Split('\n'))
        {
            var parts = line.Split('"');
            if (parts.Length < 5) continue;
            if (name is null && parts[1].Equals("name", StringComparison.OrdinalIgnoreCase)) name = parts[3];
            else if (folder is null && parts[1].Equals("installdir", StringComparison.OrdinalIgnoreCase)) folder = parts[3];
            if (name is not null && folder is not null) break;
        }
        return (name, folder);
    }
}
