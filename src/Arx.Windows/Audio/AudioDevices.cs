using TerraFX.Interop.Windows;

namespace Arx.Windows.Audio;

public sealed record AudioDevice(string Id, string Name);

public static unsafe class AudioDevices
{
    private static readonly Guid EnumeratorClass = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly PROPERTYKEY FriendlyName = new() { fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), pid = 14 };
    private const uint Active = 1;

    private static ComPtr<IMMDeviceEnumerator> Enumerator()
    {
        ComPtr<IMMDeviceEnumerator> enumerator = default;
        fixed (Guid* id = &EnumeratorClass)
            Win32.CoCreateInstance(id, null, 0x17, Win32.__uuidof<IMMDeviceEnumerator>(), (void**)enumerator.GetAddressOf()).Check("Service audio de Windows");
        return enumerator;
    }

    internal static ComPtr<IMMDevice> Open(string? id, EDataFlow flow)
    {
        using var enumerator = Enumerator();
        ComPtr<IMMDevice> device = default;
        if (id is not null)
        {
            HRESULT found;
            fixed (char* text = id) found = enumerator.Get()->GetDevice(text, device.GetAddressOf());
            uint state = 0;
            if (found.Value >= 0) device.Get()->GetState(&state);
            if (found.Value >= 0 && state == Active) return device;
            device.Dispose();
            device = default;
        }
        enumerator.Get()->GetDefaultAudioEndpoint(flow, ERole.eConsole, device.GetAddressOf())
            .Check(flow == EDataFlow.eCapture ? "Aucun micro" : "Aucune sortie audio");
        return device;
    }

    internal static string IdOf(IMMDevice* device)
    {
        char* id;
        device->GetId(&id).Check("Identifiant audio");
        string text = new(id);
        Win32.CoTaskMemFree(id);
        return text;
    }

    /// <summary>Périphérique qu'utiliserait <see cref="Open"/> maintenant, ou vide.</summary>
    internal static string Current(string? id, bool microphone)
    {
        try
        {
            using var device = Open(id, microphone ? EDataFlow.eCapture : EDataFlow.eRender);
            return IdOf(device.Get());
        }
        catch (WindowsApiException)
        {
            return "";
        }
    }

    /// <summary>Vrai si ce PC peut jouer du son en ce moment.</summary>
    public static bool HasOutput()
    {
        Win32.CoInitializeEx(null, 0);
        try { return Current(null, microphone: false).Length > 0; }
        catch (System.Runtime.InteropServices.COMException) { return false; }
    }

    /// <summary>Micros branchés et activés. Le fil appelant doit avoir initialisé COM.</summary>
    public static IReadOnlyList<AudioDevice> Microphones()
    {
        var devices = new List<AudioDevice>();
        using var enumerator = Enumerator();
        using ComPtr<IMMDeviceCollection> collection = default;
        enumerator.Get()->EnumAudioEndpoints(EDataFlow.eCapture, Active, collection.GetAddressOf()).Check("Liste des micros");
        uint count;
        collection.Get()->GetCount(&count).Check("Liste des micros");
        for (uint i = 0; i < count; i++)
        {
            using ComPtr<IMMDevice> device = default;
            if (collection.Get()->Item(i, device.GetAddressOf()).Value < 0) continue;
            devices.Add(new AudioDevice(IdOf(device.Get()), NameOf(device.Get())));
        }
        return devices;
    }

    private static string NameOf(IMMDevice* device)
    {
        using ComPtr<IPropertyStore> store = default;
        if (device->OpenPropertyStore(0, store.GetAddressOf()).Value < 0) return "?";
        PROPVARIANT value = default;
        fixed (PROPERTYKEY* key = &FriendlyName)
            if (store.Get()->GetValue(key, &value).Value < 0) return "?";
        const ushort unicodeText = 31;
        string name = value.vt == unicodeText ? new string(value.pwszVal) : "?";
        Win32.PropVariantClear(&value);
        return name;
    }
}
