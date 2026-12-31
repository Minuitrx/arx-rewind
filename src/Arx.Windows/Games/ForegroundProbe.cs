using TerraFX.Interop.Windows;

namespace Arx.Windows.Games;

public readonly record struct ForegroundWindow(HWND Window, uint ProcessId, string ExePath, HMONITOR Monitor, int Width, int Height);

/// <summary>
/// Lit la fenêtre au premier plan une fois par seconde. Aucun hook, et le seul droit demandé sur le
/// processus est celui de connaître son chemin.
/// </summary>
public sealed unsafe class ForegroundProbe
{
    private const uint SnapProcess = 2; // TH32CS_SNAPPROCESS
    private uint _lastProcess;
    private string _lastPath = "";

    public ForegroundWindow? Read()
    {
        HWND window = Win32.GetForegroundWindow();
        if (window == HWND.NULL || Win32.IsWindowVisible(window) == 0 || Win32.IsIconic(window) != 0) return null;
        uint process;
        if (Win32.GetWindowThreadProcessId(window, &process) == 0 || process == 0) return null;
        RECT client;
        if (Win32.GetClientRect(window, &client) == 0) return null;

        if (process != _lastProcess)
        {
            _lastPath = PathOf(process);
            _lastProcess = process;
        }
        if (_lastPath.Length == 0) return null;
        return new ForegroundWindow(window, process, _lastPath, Win32.MonitorFromWindow(window, MONITOR.MONITOR_DEFAULTTONEAREST),
            client.right, client.bottom);
    }

    public static bool IsAlive(HWND window) => Win32.IsWindow(window) != 0;

    public static HMONITOR MonitorOf(HWND window) => Win32.MonitorFromWindow(window, MONITOR.MONITOR_DEFAULTTONEAREST);

    private static string PathOf(uint process)
    {
        HANDLE handle = Win32.OpenProcess(PROCESS.PROCESS_QUERY_LIMITED_INFORMATION, BOOL.FALSE, process);
        if (handle != HANDLE.NULL)
        {
            try
            {
                char* buffer = stackalloc char[1024];
                uint length = 1024;
                if (Win32.QueryFullProcessImageNameW(handle, 0, buffer, &length) != 0) return new string(buffer, 0, (int)length);
            }
            finally
            {
                Win32.CloseHandle(handle);
            }
        }
        return NameFromSnapshot(process);
    }

    /// <summary>Certains anti-cheats refusent même ce droit : la liste publique des processus donne alors le nom seul.</summary>
    private static string NameFromSnapshot(uint process)
    {
        HANDLE snapshot = Win32.CreateToolhelp32Snapshot(SnapProcess, 0);
        if (snapshot == HANDLE.INVALID_VALUE) return "";
        try
        {
            PROCESSENTRY32W entry = default;
            entry.dwSize = (uint)sizeof(PROCESSENTRY32W);
            for (BOOL more = Win32.Process32FirstW(snapshot, &entry); more; more = Win32.Process32NextW(snapshot, &entry))
            {
                if (entry.th32ProcessID != process) continue;
                var name = new ReadOnlySpan<char>(&entry.szExeFile, 260);
                int end = name.IndexOf('\0');
                return (end < 0 ? name : name[..end]).ToString();
            }
            return "";
        }
        finally
        {
            Win32.CloseHandle(snapshot);
        }
    }
}
