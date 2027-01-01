global using Win32 = TerraFX.Interop.Windows.Windows;
using System.Runtime.InteropServices;
using TerraFX.Interop.Windows;

namespace Arx.Windows;

/// <summary>Fonctions Windows absentes de TerraFX.</summary>
internal static unsafe partial class NativeMethods
{
    [LibraryImport("winmm", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool PlaySoundW(void* sound, nint module, uint flags);

    [LibraryImport("avrt", StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint AvSetMmThreadCharacteristicsW(string task, ref uint index);

    [LibraryImport("avrt")]
    public static partial int AvRevertMmThreadCharacteristics(nint handle);

    [LibraryImport("kernel32")]
    public static partial ushort GetUserDefaultUILanguage();

    [LibraryImport("pdh", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int PdhOpenQueryW(string? source, nint userData, out nint query);

    [LibraryImport("pdh", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int PdhAddEnglishCounterW(nint query, string path, nint userData, out nint counter);

    [LibraryImport("pdh")]
    public static partial int PdhCollectQueryData(nint query);

    [LibraryImport("pdh")]
    public static partial int PdhGetFormattedCounterArrayW(nint counter, uint format, ref uint size, out uint count, void* items);

    [LibraryImport("pdh")]
    public static partial int PdhCloseQuery(nint query);

    [LibraryImport("advapi32", StringMarshalling = StringMarshalling.Utf16)]
    public static partial uint ControlTraceW(ulong handle, string session, void* properties, uint control);

    [LibraryImport("netapi32")]
    public static partial uint NetLocalGroupAddMembers(char* server, char* group, uint level, void** members, uint count);

    [LibraryImport("netapi32")]
    public static partial uint NetLocalGroupDelMembers(char* server, char* group, uint level, void** members, uint count);
}

public sealed class WindowsApiException(string operation, HRESULT code)
    : Exception($"{operation} : 0x{code.Value:X8} ({Marshal.GetExceptionForHR(code.Value)?.Message ?? "erreur inconnue"})")
{
    public int Code { get; } = code.Value;
}

internal static class HResultExtensions
{
    public static void Check(this HRESULT result, string operation)
    {
        if (result.Value < 0) throw new WindowsApiException(operation, result);
    }
}

/// <summary>Constantes des en-têtes Windows absentes de TerraFX.</summary>
internal static class RID { public const uint RID_INPUT = 0x10000003; }
internal static class RIM { public const uint RIM_TYPEKEYBOARD = 1; }
internal static class ULW { public const uint ULW_ALPHA = 2; }
internal static class NIM { public const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4; }
internal static class NIF { public const uint NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4, NIF_SHOWTIP = 0x80; }
internal static class NOTIFYICON { public const uint NOTIFYICON_VERSION_4 = 4; }
