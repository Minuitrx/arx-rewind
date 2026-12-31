using System.Diagnostics;
using Arx.Core.Games;
using Arx.Core.Util;
using Microsoft.Win32;

namespace Arx.Windows.Games;

/// <summary>Lit ce que Windows et Steam savent déjà des jeux installés.</summary>
public sealed class WindowsGameHints : IGameHints
{
    private static readonly long RefreshInterval = Clock.Seconds(60);
    private HashSet<string> _known = [];
    private long _loadedAt = long.MinValue / 2;

    public bool IsKnownToWindows(string exePath)
    {
        if (Clock.Now - _loadedAt > RefreshInterval)
        {
            _known = LoadGameBarList();
            _loadedAt = Clock.Now;
        }
        return _known.Contains(exePath);
    }

    private static HashSet<string> LoadGameBarList()
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var children = Registry.CurrentUser.OpenSubKey(@"System\GameConfigStore\Children");
            foreach (string name in children?.GetSubKeyNames() ?? [])
            {
                using var child = children!.OpenSubKey(name);
                if (child?.GetValue("MatchedExeFullPath") is string path && path.Length > 0) result.Add(path);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Log.Warn("jeux", $"Liste de jeux de Windows illisible : {e.Message}");
        }
        return result;
    }

    public string? ProductName(string exePath)
    {
        try { return FileVersionInfo.GetVersionInfo(exePath).ProductName; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    public IEnumerable<string> ReadSteamManifests(string steamAppsFolder)
    {
        string[] files;
        try { files = Directory.GetFiles(steamAppsFolder, "appmanifest_*.acf"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { yield break; }
        foreach (string file in files)
        {
            string text;
            try { text = File.ReadAllText(file); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            yield return text;
        }
    }
}
