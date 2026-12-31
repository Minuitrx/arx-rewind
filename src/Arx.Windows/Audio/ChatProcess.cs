using TerraFX.Interop.Windows;

namespace Arx.Windows.Audio;

/// <summary>Retrouve Discord dans la liste publique des processus, sans rien ouvrir.</summary>
internal static unsafe class ChatProcess
{
    private static readonly string[] Names = ["Discord.exe", "DiscordPTB.exe", "DiscordCanary.exe", "DiscordDevelopment.exe"];

    /// <summary>Processus principal : le son sort d'un de ses enfants. 0 si Discord n'est pas lancé.</summary>
    public static uint Find()
    {
        const uint snapProcess = 2;
        HANDLE snapshot = Win32.CreateToolhelp32Snapshot(snapProcess, 0);
        if (snapshot == HANDLE.INVALID_VALUE) return 0;
        var found = new Dictionary<uint, uint>();
        try
        {
            PROCESSENTRY32W entry = default;
            entry.dwSize = (uint)sizeof(PROCESSENTRY32W);
            for (BOOL more = Win32.Process32FirstW(snapshot, &entry); more; more = Win32.Process32NextW(snapshot, &entry))
            {
                var name = new ReadOnlySpan<char>(&entry.szExeFile, 260);
                int end = name.IndexOf('\0');
                if (end >= 0) name = name[..end];
                foreach (string candidate in Names)
                    if (name.Equals(candidate, StringComparison.OrdinalIgnoreCase)) found[entry.th32ProcessID] = entry.th32ParentProcessID;
            }
        }
        finally
        {
            Win32.CloseHandle(snapshot);
        }
        foreach (var (process, parent) in found)
            if (!found.ContainsKey(parent)) return process;
        return 0;
    }
}
