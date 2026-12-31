using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.DirectX;

namespace Arx.Windows.Graphics;

/// <summary>Lecture de l'état HDR d'un écran.</summary>
public static unsafe class Displays
{
    private const float ScRgbReferenceNits = 80;
    private const uint OnlyActivePaths = 2; // QDC_ONLY_ACTIVE_PATHS

    public static HMONITOR Primary => Win32.MonitorFromPoint(default, MONITOR.MONITOR_DEFAULTTOPRIMARY);

    /// <summary>0 si l'écran est en SDR, sinon le facteur qui ramène le blanc du bureau à 1.</summary>
    public static float HdrScale(HMONITOR monitor)
    {
        if (!IsHdr(monitor)) return 0;
        float white = SdrWhiteNits(monitor);
        return ScRgbReferenceNits / white;
    }

    private static bool IsHdr(HMONITOR monitor)
    {
        using ComPtr<IDXGIFactory1> factory = default;
        Guid* id = Win32.__uuidof<IDXGIFactory1>();
        if (CreateDXGIFactory1(id, (void**)factory.GetAddressOf()).Value < 0) return false;
        for (uint a = 0; ; a++)
        {
            using ComPtr<IDXGIAdapter1> adapter = default;
            if (factory.Get()->EnumAdapters1(a, adapter.GetAddressOf()) != S.S_OK) return false;
            for (uint o = 0; ; o++)
            {
                using ComPtr<IDXGIOutput> output = default;
                if (adapter.Get()->EnumOutputs(o, output.GetAddressOf()) != S.S_OK) break;
                using ComPtr<IDXGIOutput6> output6 = default;
                if (output.As(&output6) != S.S_OK) continue;
                DXGI_OUTPUT_DESC1 description;
                if (output6.Get()->GetDesc1(&description) != S.S_OK || description.Monitor != monitor) continue;
                return description.ColorSpace == DXGI_COLOR_SPACE_TYPE.DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020;
            }
        }
    }

    private static float SdrWhiteNits(HMONITOR monitor)
    {
        const float fallback = 200;
        MONITORINFOEXW info = default;
        info.Base.cbSize = (uint)sizeof(MONITORINFOEXW);
        if (Win32.GetMonitorInfoW(monitor, (MONITORINFO*)&info) == 0) return fallback;
        string device = Text(&info.szDevice, 32);

        uint pathCount, modeCount;
        if (Win32.GetDisplayConfigBufferSizes(OnlyActivePaths, &pathCount, &modeCount) != 0) return fallback;
        var paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
        var modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
        fixed (DISPLAYCONFIG_PATH_INFO* p = paths)
        fixed (DISPLAYCONFIG_MODE_INFO* m = modes)
            if (Win32.QueryDisplayConfig(OnlyActivePaths, &pathCount, p, &modeCount, m, null) != 0) return fallback;

        for (int i = 0; i < pathCount; i++)
        {
            DISPLAYCONFIG_SOURCE_DEVICE_NAME source = default;
            source.header.type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME;
            source.header.size = (uint)sizeof(DISPLAYCONFIG_SOURCE_DEVICE_NAME);
            source.header.adapterId = paths[i].sourceInfo.adapterId;
            source.header.id = paths[i].sourceInfo.id;
            if (Win32.DisplayConfigGetDeviceInfo(&source.header) != 0 || Text(&source.viewGdiDeviceName, 32) != device) continue;

            DISPLAYCONFIG_SDR_WHITE_LEVEL level = default;
            level.header.type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_SDR_WHITE_LEVEL;
            level.header.size = (uint)sizeof(DISPLAYCONFIG_SDR_WHITE_LEVEL);
            level.header.adapterId = paths[i].targetInfo.adapterId;
            level.header.id = paths[i].targetInfo.id;
            if (Win32.DisplayConfigGetDeviceInfo(&level.header) != 0 || level.SDRWhiteLevel == 0) return fallback;
            return level.SDRWhiteLevel / 1000f * ScRgbReferenceNits;
        }
        return fallback;
    }

    private static string Text(void* characters, int length)
    {
        var span = new ReadOnlySpan<char>(characters, length);
        int end = span.IndexOf('\0');
        return (end < 0 ? span : span[..end]).ToString();
    }

    /// <summary>Nom et mode de chaque écran, pour le diagnostic.</summary>
    public static string Describe(HMONITOR monitor)
    {
        MONITORINFOEXW info = default;
        info.Base.cbSize = (uint)sizeof(MONITORINFOEXW);
        if (Win32.GetMonitorInfoW(monitor, (MONITORINFO*)&info) == 0) return "écran inconnu";
        DEVMODEW mode = default;
        mode.dmSize = (ushort)sizeof(DEVMODEW);
        bool known = Win32.EnumDisplaySettingsW((char*)&info.szDevice, ENUM.ENUM_CURRENT_SETTINGS, &mode) != 0;
        float scale = HdrScale(monitor);
        return $"{Text(&info.szDevice, 32)} {(known ? $"{mode.dmPelsWidth}×{mode.dmPelsHeight} à {mode.dmDisplayFrequency} Hz" : "mode inconnu")}, " +
               (scale > 0 ? $"HDR (blanc du bureau {ScRgbReferenceNits / scale:0} nits)" : "SDR");
    }
}
