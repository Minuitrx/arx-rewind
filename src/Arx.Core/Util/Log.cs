using System.Globalization;
using System.Text;

namespace Arx.Core.Util;

public enum LogLevel { Debug, Info, Warn, Error }

/// <summary>Journal texte lisible, limité en taille, conçu pour être renvoyé tel quel au développeur.</summary>
public static class Log
{
    private const long MaxFileBytes = 2 * 1024 * 1024;
    private const int MaxFiles = 5;

    private static readonly Lock Gate = new();
    private static StreamWriter? _writer;
    private static string? _directory;
    private static string _baseName = "arx";
    private static bool _console;

    public static string? Directory => _directory;

    public static void Open(string directory, string baseName, bool alsoConsole = false)
    {
        lock (Gate)
        {
            System.IO.Directory.CreateDirectory(directory);
            _directory = directory;
            _baseName = baseName;
            _console = alsoConsole;
            OpenWriter();
        }
    }

    public static void Close()
    {
        lock (Gate)
        {
            _writer?.Dispose();
            _writer = null;
        }
    }

    public static void Debug(string area, string message) => Write(LogLevel.Debug, area, message);
    public static void Info(string area, string message) => Write(LogLevel.Info, area, message);
    public static void Warn(string area, string message) => Write(LogLevel.Warn, area, message);
    public static void Error(string area, string message) => Write(LogLevel.Error, area, message);
    public static void Error(string area, string message, Exception exception) =>
        Write(LogLevel.Error, area, $"{message} : {exception}");

    private static void Write(LogLevel level, string area, string message)
    {
        string tag = level switch
        {
            LogLevel.Debug => "DÉTAIL",
            LogLevel.Info => "INFO  ",
            LogLevel.Warn => "ALERTE",
            _ => "ERREUR",
        };
        string line = string.Create(CultureInfo.InvariantCulture,
            $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {tag} [{area}] {message}");

        lock (Gate)
        {
            if (_console) Console.WriteLine(line);
            if (_writer is null) return;
            try
            {
                _writer.WriteLine(line);
                if (_writer.BaseStream.Length > MaxFileBytes) Rotate();
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or UnauthorizedAccessException)
            {
                // Le journal ne doit jamais faire tomber l'enregistrement (disque plein, par exemple).
            }
        }
    }

    private static string FilePath(int index) =>
        Path.Combine(_directory!, index == 0 ? $"{_baseName}.log" : $"{_baseName}.{index}.log");

    private static void OpenWriter()
    {
        _writer?.Dispose();
        _writer = null;
        try
        {
            var stream = new FileStream(FilePath(0), FileMode.Append, FileAccess.Write,
                FileShare.ReadWrite | FileShare.Delete, 4096);
            _writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (_console) Console.Error.WriteLine($"Journal indisponible : {e.Message}");
        }
    }

    private static void Rotate()
    {
        _writer?.Dispose();
        _writer = null;
        for (int i = MaxFiles - 1; i >= 1; i--)
        {
            string from = FilePath(i - 1);
            if (File.Exists(from)) File.Move(from, FilePath(i), overwrite: true);
        }
        OpenWriter();
    }
}
