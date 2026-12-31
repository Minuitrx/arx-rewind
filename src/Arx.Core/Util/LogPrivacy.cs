namespace Arx.Core.Util;

/// <summary>Retire des journaux ce qui identifie la personne.</summary>
public static class LogPrivacy
{
    /// <summary>En dessous, un nom d'utilisateur se confondrait avec un bout de mot ordinaire.</summary>
    private const int MinNameLength = 3;

    public static string Mask(string text, string profileFolder, string userName, string machineName)
    {
        if (profileFolder.Length > 3)
        {
            text = text.Replace(profileFolder, "%PROFIL%", StringComparison.OrdinalIgnoreCase);
            // Le JSON double les barres obliques inverses.
            text = text.Replace(profileFolder.Replace(@"\", @"\\"), "%PROFIL%", StringComparison.OrdinalIgnoreCase);
        }
        if (userName.Length >= MinNameLength) text = text.Replace(userName, "%UTILISATEUR%", StringComparison.OrdinalIgnoreCase);
        if (machineName.Length >= MinNameLength) text = text.Replace(machineName, "%PC%", StringComparison.OrdinalIgnoreCase);
        return text;
    }
}
