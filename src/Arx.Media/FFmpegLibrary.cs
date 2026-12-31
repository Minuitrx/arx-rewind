using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Arx.Core.Util;

namespace Arx.Media;

/// <summary>Charge les DLL FFmpeg livrées avec l'application et redirige leurs messages vers le journal.</summary>
public static unsafe class FFmpegLibrary
{
    private const int LogWarning = 24;
    private const int LogError = 16;
    private const uint ExpectedCodecMajor = 62;
    private const uint ExpectedUtilMajor = 60;

    private static readonly Dictionary<string, string> WindowsNames = new()
    {
        ["avutil"] = "avutil-60.dll", ["swresample"] = "swresample-6.dll",
        ["avcodec"] = "avcodec-62.dll", ["avformat"] = "avformat-62.dll",
    };

    private static readonly Dictionary<string, string> LinuxNames = new()
    {
        ["avutil"] = "libavutil.so.60", ["swresample"] = "libswresample.so.6",
        ["avcodec"] = "libavcodec.so.62", ["avformat"] = "libavformat.so.62",
    };

    private static readonly Lock Gate = new();
    private static readonly Dictionary<string, nint> Handles = [];
    private static bool _initialized;
    private static volatile bool s_probing;

    /// <summary>
    /// Vrai pendant l'essai d'un encodeur. Son absence est une situation normale : FFmpeg la signale
    /// comme une erreur, le journal la garde en simple détail.
    /// </summary>
    internal static bool Probing { get => s_probing; set => s_probing = value; }

    /// <summary>Fichiers à livrer avec l'application.</summary>
    public static IReadOnlyCollection<string> WindowsFiles => WindowsNames.Values;

    public static string Version { get; private set; } = "";

    public static void Initialize(string folder)
    {
        lock (Gate)
        {
            if (_initialized) return;
            var names = OperatingSystem.IsWindows() ? WindowsNames : LinuxNames;
            // L'ordre compte : chaque bibliothèque trouve les précédentes déjà chargées.
            foreach (var (name, file) in names)
            {
                string path = Path.Combine(folder, file);
                if (!File.Exists(path)) throw new FileNotFoundException($"Fichier FFmpeg manquant : {path}", path);
                Handles[name] = NativeLibrary.Load(path);
            }
            NativeLibrary.SetDllImportResolver(typeof(FFmpegLibrary).Assembly, Resolve);

            uint util = FF.avutil_version() >> 16, codec = FF.avcodec_version() >> 16;
            if (util != ExpectedUtilMajor || codec != ExpectedCodecMajor)
                throw new InvalidOperationException($"Version de FFmpeg inattendue : avcodec {codec}, avutil {util}.");
            uint full = FF.avcodec_version();
            Version = $"avcodec {full >> 16}.{full >> 8 & 0xFF}.{full & 0xFF}";

            FF.av_log_set_level(LogWarning);
            FF.av_log_set_callback(&OnLog);
            _initialized = true;
        }
    }

    private static nint Resolve(string name, Assembly assembly, DllImportSearchPath? search) =>
        Handles.TryGetValue(name, out nint handle) ? handle : 0;

    public static string Describe(int code)
    {
        byte* buffer = stackalloc byte[256];
        return FF.av_strerror(code, buffer, 256) == 0 ? Marshal.PtrToStringUTF8((nint)buffer) ?? "" : "erreur inconnue";
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnLog(void* source, int level, byte* format, void* arguments)
    {
        if (level > LogWarning) return;
        try
        {
            const int size = 1024;
            byte* line = stackalloc byte[size];
            int prefix = 1;
            int length = FF.av_log_format_line2(source, level, format, arguments, line, size, &prefix);
            if (length <= 0) return;
            string text = Encoding.UTF8.GetString(line, Math.Min(length, size - 1)).Trim();
            if (text.Length == 0) return;
            if (s_probing) Log.Debug("ffmpeg", text);
            else if (level <= LogError) Log.Error("ffmpeg", text);
            else Log.Warn("ffmpeg", text);
        }
        catch
        {
            // Une exception ne doit jamais traverser du code natif.
        }
    }
}
