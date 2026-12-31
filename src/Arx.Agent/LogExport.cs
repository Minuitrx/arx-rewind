using Arx.Core.Config;
using System.IO.Compression;
using System.Text;
using Arx.Core.Util;
using Arx.Windows.Diagnostics;

namespace Arx.Agent;

/// <summary>Rassemble journaux et réglages dans une archive, sans le nom de l'utilisateur Windows.</summary>
internal static class LogExport
{
    public static string Create()
    {
        string path = Path.Combine(AppPaths.Desktop, $"ARX REWIND journaux {DateTime.Now:yyyy-MM-dd HH-mm-ss}.zip");
        using (var archive = new ZipArchive(File.Create(path), ZipArchiveMode.Create))
        {
            Add(archive, "systeme.txt", string.Join(Environment.NewLine, SystemReport.Lines()));
            if (File.Exists(AppPaths.Settings)) Add(archive, "reglages.json", Read(AppPaths.Settings));
            foreach (string file in Directory.GetFiles(AppPaths.Logs)) Add(archive, Path.GetFileName(file), Read(file));
        }
        Log.Info("journaux", $"Export : {path}");
        return path;
    }

    private static string Read(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return LogPrivacy.Mask(reader.ReadToEnd(), AppPaths.Profile, Environment.UserName, Environment.MachineName);
    }

    private static void Add(ZipArchive archive, string name, string text)
    {
        using var writer = new StreamWriter(archive.CreateEntry(name, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
        writer.Write(text);
    }
}
