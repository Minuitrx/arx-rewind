using System.Runtime.InteropServices;
using Arx.Core.Capture;
using Arx.Core.Util;
using Arx.Windows.Graphics;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using TerraFX.Interop.WinRT;
using Windows.Foundation.Metadata;
using Windows.Graphics.Capture;
using WinRT;
using DirectXPixelFormat = Windows.Graphics.DirectX.DirectXPixelFormat;
using IDirect3DDevice = Windows.Graphics.DirectX.Direct3D11.IDirect3DDevice;
using SizeInt32 = Windows.Graphics.SizeInt32;
using WinRTNative = TerraFX.Interop.WinRT.WinRT;

// Les propriétés récentes sont testées une à une avec ApiInformation avant usage.
#pragma warning disable CA1416

namespace Arx.Windows.Capture;

/// <summary>Une image livrée par Windows. La zone utile exclut la barre de titre et les bordures.</summary>
public sealed unsafe class CapturedFrame : IDisposable
{
    private readonly Direct3D11CaptureFrame _frame;
    private ComPtr<ID3D11Texture2D> _texture;

    internal CapturedFrame(Direct3D11CaptureFrame frame, PixelRect crop)
    {
        _frame = frame;
        Crop = crop;
        var surface = ((IWinRTObject)frame.Surface).NativeObject.ThisPtr;
        using ComPtr<IDirect3DDxgiInterfaceAccess> access = default;
        ((IUnknown*)surface)->QueryInterface(Win32.__uuidof<IDirect3DDxgiInterfaceAccess>(), (void**)access.GetAddressOf())
            .Check("Accès à l'image capturée");
        access.Get()->GetInterface(Win32.__uuidof<ID3D11Texture2D>(), (void**)_texture.GetAddressOf()).Check("Texture capturée");
    }

    public ID3D11Texture2D* Texture => _texture.Get();
    public PixelRect Crop { get; }
    public long CapturedTicks => _frame.SystemRelativeTime.Ticks;

    public void Dispose()
    {
        _texture.Dispose();
        _frame.Dispose();
    }
}

/// <summary>
/// Windows.Graphics.Capture, lu à la demande. Aucun code n'entre dans le jeu : c'est le compositeur
/// de Windows qui fournit l'image.
/// </summary>
public sealed unsafe class ScreenCapture : IDisposable
{
    // Une image retenue (la dernière), une en réception et une prête.
    private const int PoolSize = 3;
    private const string SessionType = "Windows.Graphics.Capture.GraphicsCaptureSession";

    private readonly HWND _window;
    private readonly bool _wholeMonitor;
    private readonly DirectXPixelFormat _format;
    private readonly IDirect3DDevice _device;
    private readonly GraphicsCaptureItem _item;
    private readonly Direct3D11CaptureFramePool _pool;
    private readonly GraphicsCaptureSession _session;
    private SizeInt32 _poolSize;

    public ScreenCapture(GpuDevice gpu, HWND window, HMONITOR monitor, bool wholeMonitor, bool hdr, bool cursor, int fps)
    {
        _window = window;
        _wholeMonitor = wholeMonitor;
        _format = hdr ? DirectXPixelFormat.R16G16B16A16Float : DirectXPixelFormat.B8G8R8A8UIntNormalized;
        _item = CreateItem(window, monitor, wholeMonitor);
        _device = gpu.CreateWinRTDevice();
        _poolSize = _item.Size;
        if (_poolSize.Width <= 0 || _poolSize.Height <= 0) throw new InvalidOperationException("La fenêtre à capturer est vide.");
        _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_device, _format, PoolSize, _poolSize);
        _session = _pool.CreateCaptureSession(_item);
        Configure(cursor, fps);
        _session.StartCapture();
    }

    public static bool IsSupported => GraphicsCaptureSession.IsSupported();

    /// <summary>Vrai si Windows permet de retirer le liseré jaune.</summary>
    public static bool CanHideBorder => ApiInformation.IsPropertyPresent(SessionType, "IsBorderRequired");

    /// <summary>Demande une fois l'autorisation de capturer sans liseré. Sans effet sous Windows 10.</summary>
    public static void RequestBorderless()
    {
        if (!CanHideBorder) return;
        try
        {
            var request = GraphicsCaptureAccess.RequestAccessAsync(GraphicsCaptureAccessKind.Borderless).AsTask();
            if (request.Wait(TimeSpan.FromSeconds(3))) Log.Info("capture", $"Capture sans liseré : {request.Result}");
            else Log.Warn("capture", "Pas de réponse de Windows pour la capture sans liseré.");
        }
        catch (Exception e)
        {
            Log.Warn("capture", $"Capture sans liseré refusée : {e.Message}");
        }
    }

    private static GraphicsCaptureItem CreateItem(HWND window, HMONITOR monitor, bool wholeMonitor)
    {
        const string name = "Windows.Graphics.Capture.GraphicsCaptureItem";
        var itemId = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");
        HSTRING className;
        fixed (char* text = name) WinRTNative.WindowsCreateString(text, (uint)name.Length, &className).Check("Capture d'écran");
        try
        {
            using ComPtr<IGraphicsCaptureItemInterop> interop = default;
            WinRTNative.RoGetActivationFactory(className, Win32.__uuidof<IGraphicsCaptureItemInterop>(), (void**)interop.GetAddressOf())
                .Check("Accès à Windows.Graphics.Capture");
            void* item;
            var result = wholeMonitor
                ? interop.Get()->CreateForMonitor(monitor, &itemId, &item)
                : interop.Get()->CreateForWindow(window, &itemId, &item);
            result.Check(wholeMonitor ? "Capture de l'écran" : "Capture de la fenêtre");
            try { return GraphicsCaptureItem.FromAbi((nint)item); }
            finally { Marshal.Release((nint)item); }
        }
        finally
        {
            WinRTNative.WindowsDeleteString(className);
        }
    }

    private void Configure(bool cursor, int fps)
    {
        Try("IsCursorCaptureEnabled", () => _session.IsCursorCaptureEnabled = cursor);
        Try("IsBorderRequired", () => _session.IsBorderRequired = false);
        // Windows 11 24H2 : le compositeur saute lui-même les images inutiles, avec une petite avance pour ne rien rater.
        Try("MinUpdateInterval", () => _session.MinUpdateInterval = TimeSpan.FromSeconds(0.8 / fps));

        static void Try(string property, Action apply)
        {
            if (!ApiInformation.IsPropertyPresent(SessionType, property)) return;
            try { apply(); }
            catch (Exception e) { Log.Warn("capture", $"Réglage {property} refusé : {e.Message}"); }
        }
    }

    /// <summary>L'image la plus récente depuis le dernier appel, ou nul si rien n'a changé.</summary>
    public CapturedFrame? TryGetLatest()
    {
        Direct3D11CaptureFrame? latest = null;
        while (_pool.TryGetNextFrame() is { } next)
        {
            latest?.Dispose();
            latest = next;
        }
        if (latest is null) return null;

        var content = latest.ContentSize;
        int width = Math.Min(content.Width, _poolSize.Width), height = Math.Min(content.Height, _poolSize.Height);
        CapturedFrame? frame = null;
        if (width > 0 && height > 0) frame = new CapturedFrame(latest, UsefulArea(width, height));
        else latest.Dispose();

        if (content.Width > 0 && content.Height > 0 && (content.Width != _poolSize.Width || content.Height != _poolSize.Height))
        {
            _poolSize = content;
            _pool.Recreate(_device, _format, PoolSize, content);
        }
        return frame;
    }

    private PixelRect UsefulArea(int width, int height)
    {
        var whole = new PixelRect(0, 0, width, height);
        if (_wholeMonitor || Win32.IsIconic(_window) != 0) return whole;
        RECT client, bounds;
        POINT corner = default;
        if (Win32.GetClientRect(_window, &client) == 0 || client.right <= 0 || client.bottom <= 0) return whole;
        if (Win32.DwmGetWindowAttribute(_window, (uint)DWMWINDOWATTRIBUTE.DWMWA_EXTENDED_FRAME_BOUNDS, &bounds, (uint)sizeof(RECT)).Value < 0) return whole;
        if (Win32.ClientToScreen(_window, &corner) == 0) return whole;

        int x = Math.Clamp(corner.x - bounds.left, 0, width - 1), y = Math.Clamp(corner.y - bounds.top, 0, height - 1);
        return new PixelRect(x, y, Math.Min(client.right, width - x), Math.Min(client.bottom, height - y));
    }

    public void Dispose()
    {
        _session.Dispose();
        _pool.Dispose();
        _device.Dispose();
    }
}
