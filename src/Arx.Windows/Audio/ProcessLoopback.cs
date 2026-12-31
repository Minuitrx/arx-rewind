using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using TerraFX.Interop.Windows;

namespace Arx.Windows.Audio;

/// <summary>Demande à Windows le son d'un seul programme (Windows 10 2004 et plus récent).</summary>
internal static unsafe class ProcessLoopback
{
    private static readonly Guid CompletionHandlerId = new("41D949AB-9862-444A-80F6-C261334DA5EB");
    private static readonly Guid UnknownId = new("00000000-0000-0000-C000-000000000046");
    private static readonly Guid AgileId = new("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90");
    private static readonly void** Table = CreateTable();

    /// <summary>Objet COM minimal, écrit à la main : Windows l'appelle quand l'ouverture est terminée.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Handler
    {
        public void** Table;
        public int References;
        public HANDLE Done;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlobVariant
    {
        public ushort Type;
        public ushort Reserved1, Reserved2, Reserved3;
        public uint Size;
        public void* Data;
    }

    public static void Activate(uint processId, IAudioClient** client)
    {
        AUDIOCLIENT_ACTIVATION_PARAMS parameters = default;
        parameters.ActivationType = AUDIOCLIENT_ACTIVATION_TYPE.AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK;
        parameters.ProcessLoopbackParams.TargetProcessId = processId;
        parameters.ProcessLoopbackParams.ProcessLoopbackMode = PROCESS_LOOPBACK_MODE.PROCESS_LOOPBACK_MODE_INCLUDE_TARGET_PROCESS_TREE;
        BlobVariant variant = new() { Type = 65, Size = (uint)sizeof(AUDIOCLIENT_ACTIVATION_PARAMS), Data = &parameters };

        var handler = (Handler*)NativeMemory.AllocZeroed((nuint)sizeof(Handler));
        handler->Table = Table;
        handler->References = 1;
        handler->Done = Win32.CreateEventW(null, BOOL.TRUE, BOOL.FALSE, null);
        using ComPtr<IActivateAudioInterfaceAsyncOperation> operation = default;
        try
        {
            fixed (char* device = @"VAD\Process_Loopback")
                Win32.ActivateAudioInterfaceAsync(device, Win32.__uuidof<IAudioClient>(), (PROPVARIANT*)&variant,
                    (IActivateAudioInterfaceCompletionHandler*)handler, operation.GetAddressOf()).Check("Son du programme");
            if (Win32.WaitForSingleObject(handler->Done, 3000) != 0) throw new TimeoutException("Windows n'a pas ouvert le son du programme à temps.");
            HRESULT activated;
            using ComPtr<IUnknown> unknown = default;
            operation.Get()->GetActivateResult(&activated, unknown.GetAddressOf()).Check("Son du programme");
            activated.Check("Son du programme");
            unknown.Get()->QueryInterface(Win32.__uuidof<IAudioClient>(), (void**)client).Check("Son du programme");
        }
        finally
        {
            Release(handler);
        }
    }

    private static void** CreateTable()
    {
        var table = (void**)NativeMemory.Alloc((nuint)(4 * sizeof(void*)));
        table[0] = (delegate* unmanaged<Handler*, Guid*, void**, int>)&QueryInterface;
        table[1] = (delegate* unmanaged<Handler*, uint>)&AddReference;
        table[2] = (delegate* unmanaged<Handler*, uint>)&ReleaseReference;
        table[3] = (delegate* unmanaged<Handler*, void*, int>)&Completed;
        return table;
    }

    [UnmanagedCallersOnly]
    private static int QueryInterface(Handler* self, Guid* id, void** result)
    {
        if (*id == UnknownId || *id == CompletionHandlerId || *id == AgileId)
        {
            Interlocked.Increment(ref self->References);
            *result = self;
            return 0;
        }
        *result = null;
        return unchecked((int)0x80004002);
    }

    [UnmanagedCallersOnly]
    private static uint AddReference(Handler* self) => (uint)Interlocked.Increment(ref self->References);

    [UnmanagedCallersOnly]
    private static uint ReleaseReference(Handler* self) => Release(self);

    private static uint Release(Handler* self)
    {
        int left = Interlocked.Decrement(ref self->References);
        if (left == 0)
        {
            Win32.CloseHandle(self->Done);
            NativeMemory.Free(self);
        }
        return (uint)left;
    }

    [UnmanagedCallersOnly]
    private static int Completed(Handler* self, void* operation)
    {
        Win32.SetEvent(self->Done);
        return 0;
    }
}
