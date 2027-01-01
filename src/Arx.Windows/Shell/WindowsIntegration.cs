using Arx.Core.Util;
using Microsoft.Win32;
using TerraFX.Interop.Windows;

namespace Arx.Windows.Shell;

/// <summary>Démarrage automatique, langue, relance après plantage et boîte d'erreur.</summary>
public static unsafe class WindowsIntegration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunName = "ARX REWIND";
    private const int FrenchPrimaryLanguage = 0x0C;

    public static bool SystemIsFrench => (NativeMethods.GetUserDefaultUILanguage() & 0x3FF) == FrenchPrimaryLanguage;

    /// <summary>Réglage « Effets d'animation » de Windows, dans Accessibilité.</summary>
    public static unsafe bool AnimationsEnabled
    {
        get
        {
            BOOL enabled = true;
            return Win32.SystemParametersInfoW(SPI.SPI_GETCLIENTAREAANIMATION, 0, &enabled, 0) == 0 || enabled;
        }
    }

    public static void SetAutostart(bool enabled, string arguments)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled) key.SetValue(RunName, $"\"{Environment.ProcessPath}\" {arguments}");
            else key.DeleteValue(RunName, throwOnMissingValue: false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Log.Warn("démarrage", $"Lancement avec Windows non modifié : {e.Message}");
        }
    }

    /// <summary>Demande à Windows de relancer l'agent s'il plante. Le lancement au démarrage du PC est géré à part.</summary>
    public static void RestartAfterCrash(string arguments)
    {
        const uint noPatch = 4, noReboot = 8;
        fixed (char* text = arguments) Win32.RegisterApplicationRestart(text, noPatch | noReboot);
    }

    /// <summary>
    /// Windows 11 ralentit les programmes d'arrière-plan et réduit la précision de leurs minuteurs.
    /// L'agent s'en exclut pour garder une cadence régulière.
    /// </summary>
    public static void DisablePowerThrottling()
    {
        const uint executionSpeed = 1, ignoreTimerResolution = 4;
        var state = new PROCESS_POWER_THROTTLING_STATE { Version = 1, ControlMask = executionSpeed | ignoreTimerResolution };
        if (Win32.SetProcessInformation(Win32.GetCurrentProcess(), PROCESS_INFORMATION_CLASS.ProcessPowerThrottling, &state, (uint)sizeof(PROCESS_POWER_THROTTLING_STATE)) != 0) return;
        state.ControlMask = executionSpeed;
        Win32.SetProcessInformation(Win32.GetCurrentProcess(), PROCESS_INFORMATION_CLASS.ProcessPowerThrottling, &state, (uint)sizeof(PROCESS_POWER_THROTTLING_STATE));
    }

    public static void InitializeUiThread()
    {
        Win32.CoInitializeEx(null, (uint)COINIT.COINIT_APARTMENTTHREADED);
        PopupMenu.AllowDarkMode();
    }

    public static void ShowError(string title, string message)
    {
        fixed (char* t = title, m = message) Win32.MessageBoxW(HWND.NULL, m, t, MB.MB_OK | MB.MB_ICONERROR);
    }
}
