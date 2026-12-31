using System.Runtime.InteropServices;
using Arx.Core.Util;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;
using static TerraFX.Interop.DirectX.D3D11;
using static TerraFX.Interop.DirectX.D3D_DRIVER_TYPE;
using static TerraFX.Interop.DirectX.DirectX;
using WinRTNative = TerraFX.Interop.WinRT.WinRT;

namespace Arx.Windows.Graphics;

public sealed record AdapterInfo(string Name, uint VendorId, uint DeviceId, ulong DedicatedMemory, bool IsSoftware, string DriverVersion);

/// <summary>Un périphérique Direct3D 11 ouvert sur la carte qui affiche un écran donné.</summary>
public sealed unsafe class GpuDevice : IDisposable
{
    private const uint BasicRenderVendor = 0x1414;
    private const int CapturePriority = 7;
    private ComPtr<ID3D11Device> _device;
    private ComPtr<ID3D11DeviceContext> _context;

    private GpuDevice(AdapterInfo adapter) => Adapter = adapter;

    public AdapterInfo Adapter { get; }
    public ID3D11Device* Device => _device.Get();
    public ID3D11DeviceContext* Context => _context.Get();

    /// <summary>
    /// Choisit la carte reliée à l'écran. Sur un PC équipé de deux GPU, dont celui du processeur,
    /// prendre la première de la liste ferait transiter chaque image d'une carte à l'autre.
    /// </summary>
    public static GpuDevice CreateFor(HMONITOR monitor)
    {
        using ComPtr<IDXGIFactory1> factory = default;
        CreateDXGIFactory1(Win32.__uuidof<IDXGIFactory1>(), (void**)factory.GetAddressOf()).Check("Ouverture de DXGI");
        using ComPtr<IDXGIAdapter1> chosen = default;
        for (uint i = 0; ; i++)
        {
            using ComPtr<IDXGIAdapter1> adapter = default;
            if (factory.Get()->EnumAdapters1(i, adapter.GetAddressOf()) != S.S_OK) break;
            if (chosen.Get() == null) adapter.CopyTo(chosen.GetAddressOf()).Check("Choix de la carte");
            if (!OwnsMonitor(adapter.Get(), monitor)) continue;
            chosen.Reset();
            adapter.CopyTo(chosen.GetAddressOf()).Check("Choix de la carte");
            break;
        }
        return Create(chosen.Get());
    }

    /// <summary>Rendu logiciel de Windows, pour les tests automatiques.</summary>
    public static GpuDevice CreateSoftware() => Create(null);

        private static bool OwnsMonitor(IDXGIAdapter1* adapter, HMONITOR monitor)
    {
        for (uint i = 0; ; i++)
        {
            using ComPtr<IDXGIOutput> output = default;
            if (adapter->EnumOutputs(i, output.GetAddressOf()) != S.S_OK) return false;
            DXGI_OUTPUT_DESC description;
            if (output.Get()->GetDesc(&description) == S.S_OK && description.Monitor == monitor) return true;
        }
    }

    private static GpuDevice Create(IDXGIAdapter1* adapter)
    {
        var info = adapter == null
            ? new AdapterInfo("Rendu logiciel (WARP)", BasicRenderVendor, 0, 0, true, "")
            : Describe(adapter);
        var gpu = new GpuDevice(info);
        try
        {
            uint flags = (uint)D3D11_CREATE_DEVICE_FLAG.D3D11_CREATE_DEVICE_BGRA_SUPPORT;
            uint video = flags | (uint)D3D11_CREATE_DEVICE_FLAG.D3D11_CREATE_DEVICE_VIDEO_SUPPORT;
            var driver = adapter == null ? D3D_DRIVER_TYPE_WARP : D3D_DRIVER_TYPE_UNKNOWN;
            var result = D3D11CreateDevice((IDXGIAdapter*)adapter, driver, HMODULE.NULL, video, null, 0, D3D11_SDK_VERSION,
                gpu._device.GetAddressOf(), null, gpu._context.GetAddressOf());
            if (result.Value < 0)
                result = D3D11CreateDevice((IDXGIAdapter*)adapter, driver, HMODULE.NULL, flags, null, 0, D3D11_SDK_VERSION,
                    gpu._device.GetAddressOf(), null, gpu._context.GetAddressOf());
            result.Check($"Ouverture de la carte {info.Name}");

            // Les encodeurs utilisent ce périphérique depuis leurs propres fils.
            using ComPtr<ID3D11Multithread> multithread = default;
            if (gpu._context.As(&multithread) == S.S_OK) multithread.Get()->SetMultithreadProtected(BOOL.TRUE);

            // Le travail demandé est minuscule : passer devant évite les images manquées quand le jeu sature le GPU.
            using ComPtr<IDXGIDevice> dxgi = default;
            if (gpu._device.As(&dxgi) == S.S_OK) dxgi.Get()->SetGPUThreadPriority(CapturePriority);
            return gpu;
        }
        catch
        {
            gpu.Dispose();
            throw;
        }
    }

    private static AdapterInfo Describe(IDXGIAdapter1* adapter)
    {
        DXGI_ADAPTER_DESC1 description;
        adapter->GetDesc1(&description).Check("Lecture de la carte graphique");
        string name = new ReadOnlySpan<char>(&description.Description, 128).ToString();
        int end = name.IndexOf('\0');
        LARGE_INTEGER version;
        string driver = adapter->CheckInterfaceSupport(Win32.__uuidof<IDXGIDevice>(), &version) == S.S_OK
            ? $"{version.QuadPart >> 48 & 0xFFFF}.{version.QuadPart >> 32 & 0xFFFF}.{version.QuadPart >> 16 & 0xFFFF}.{version.QuadPart & 0xFFFF}"
            : "inconnu";
        bool software = (description.Flags & (uint)DXGI_ADAPTER_FLAG.DXGI_ADAPTER_FLAG_SOFTWARE) != 0 || description.VendorId == BasicRenderVendor;
        return new AdapterInfo(end < 0 ? name : name[..end], description.VendorId, description.DeviceId,
            description.DedicatedVideoMemory, software, driver);
    }

    /// <summary>Toutes les cartes du PC, pour le diagnostic.</summary>
    public static List<AdapterInfo> ListAdapters()
    {
        var list = new List<AdapterInfo>();
        using ComPtr<IDXGIFactory1> factory = default;
        if (CreateDXGIFactory1(Win32.__uuidof<IDXGIFactory1>(), (void**)factory.GetAddressOf()).Value < 0) return list;
        for (uint i = 0; ; i++)
        {
            using ComPtr<IDXGIAdapter1> adapter = default;
            if (factory.Get()->EnumAdapters1(i, adapter.GetAddressOf()) != S.S_OK) return list;
            list.Add(Describe(adapter.Get()));
        }
    }

    /// <summary>Le même périphérique, sous la forme attendue par Windows.Graphics.Capture.</summary>
    public IDirect3DDevice CreateWinRTDevice()
    {
        using ComPtr<IDXGIDevice> dxgi = default;
        _device.As(&dxgi).Check("Accès à DXGI");
        TerraFX.Interop.WinRT.IInspectable* inspectable;
        WinRTNative.CreateDirect3D11DeviceFromDXGIDevice(dxgi.Get(), &inspectable).Check("Périphérique de capture");
        try { return MarshalInterface<IDirect3DDevice>.FromAbi((nint)inspectable); }
        finally { Marshal.Release((nint)inspectable); }
    }

    /// <summary>Vrai tant que le pilote répond.</summary>
    public bool IsAlive => _device.Get()->GetDeviceRemovedReason() == S.S_OK;

    public ComPtr<ID3D11Texture2D> CreateTexture(int width, int height, DXGI_FORMAT format, uint bind,
        D3D11_USAGE usage = D3D11_USAGE.D3D11_USAGE_DEFAULT, uint cpuAccess = 0)
    {
        var description = new D3D11_TEXTURE2D_DESC
        {
            Width = (uint)width, Height = (uint)height, MipLevels = 1, ArraySize = 1, Format = format,
            SampleDesc = new DXGI_SAMPLE_DESC { Count = 1 }, Usage = usage, BindFlags = bind, CPUAccessFlags = cpuAccess,
        };
        ComPtr<ID3D11Texture2D> texture = default;
        Device->CreateTexture2D(&description, null, texture.GetAddressOf()).Check($"Texture {format} {width}×{height}");
        return texture;
    }

    public void Dispose()
    {
        if (_context.Get() != null)
        {
            _context.Get()->ClearState();
            _context.Get()->Flush();
        }
        _context.Dispose();
        _device.Dispose();
        Log.Debug("gpu", $"Périphérique fermé : {Adapter.Name}");
    }
}
