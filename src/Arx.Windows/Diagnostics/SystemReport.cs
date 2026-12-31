using System.Runtime.InteropServices;
using Arx.Windows.Capture;
using Arx.Windows.Graphics;
using Microsoft.Win32;
using TerraFX.Interop.Windows;

namespace Arx.Windows.Diagnostics;

/// <summary>Description du PC écrite en tête de journal. Aucun numéro de série, aucun nom.</summary>
public static unsafe class SystemReport
{
    public static IEnumerable<string> Lines()
    {
        yield return $"Windows {Environment.OSVersion.Version}{Edition()}, {RuntimeInformation.OSArchitecture}";
        yield return $"Processeur : {Cpu()}, {Environment.ProcessorCount} fils, {MemoryGb():0} Go de RAM";
        foreach (var adapter in GpuDevice.ListAdapters())
            yield return $"Carte : {adapter.Name}, {adapter.DedicatedMemory / 1048576.0:0} Mo, pilote {adapter.DriverVersion}" +
                         (adapter.IsSoftware ? " (logicielle)" : "");
        yield return $"Écran principal : {Displays.Describe(Displays.Primary)}";
        yield return $"Capture : {(ScreenCapture.IsSupported ? "disponible" : "INDISPONIBLE")}, " +
                     $"{(ScreenCapture.CanHideBorder ? "sans liseré possible" : "liseré jaune imposé par Windows")}";
    }

    private static double MemoryGb()
    {
        MEMORYSTATUSEX status = default;
        status.dwLength = (uint)sizeof(MEMORYSTATUSEX);
        return Win32.GlobalMemoryStatusEx(&status) != 0 ? status.ullTotalPhys / 1073741824.0 : 0;
    }

    private static string Cpu() => Read(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString")?.Trim() ?? "inconnu";

    private static string Edition()
    {
        string? version = Read(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "DisplayVersion");
        return version is null ? "" : $" ({version})";
    }

    private static string? Read(string path, string name)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(path);
            return key?.GetValue(name) as string;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }
}
