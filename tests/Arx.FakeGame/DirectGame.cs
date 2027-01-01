using Arx.Core.Util;
using Arx.Windows.Shell;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using Win32 = TerraFX.Interop.Windows.Windows;

/// <summary>Un jeu Direct3D qui se fige 400 ms à chaque dizaine de secondes de l'horloge : la mesure doit le voir au bon endroit.</summary>
internal sealed unsafe class DirectGame : MessageWindow
{
    public const int FreezeMs = 400;
    private volatile bool _stop;
    private readonly Thread _thread;

    public DirectGame() : base("ArxJeuDirect", WS.WS_OVERLAPPED | WS.WS_CAPTION | WS.WS_SYSMENU, 0)
    {
        Win32.SetWindowPos(Handle, HWND.NULL, 10, 10, 980, 580, SWP.SWP_NOZORDER);
        fixed (char* title = "ARX jeu Direct3D") Win32.SetWindowTextW(Handle, title);
        Win32.ShowWindow(Handle, SW.SW_SHOW);
        Win32.SetForegroundWindow(Handle);
        _thread = new Thread(Draw) { IsBackground = true };
        _thread.Start();
    }

    private void Draw()
    {
        DXGI_SWAP_CHAIN_DESC wanted = default;
        wanted.BufferCount = 2;
        wanted.BufferDesc.Format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM;
        wanted.BufferUsage = DXGI.DXGI_USAGE_RENDER_TARGET_OUTPUT;
        wanted.OutputWindow = Handle;
        wanted.SampleDesc.Count = 1;
        wanted.Windowed = BOOL.TRUE;
        wanted.SwapEffect = DXGI_SWAP_EFFECT.DXGI_SWAP_EFFECT_FLIP_DISCARD;
        IDXGISwapChain* chain;
        ID3D11Device* device;
        ID3D11DeviceContext* context;
        HRESULT result = DirectX.D3D11CreateDeviceAndSwapChain(null, D3D_DRIVER_TYPE.D3D_DRIVER_TYPE_WARP, HMODULE.NULL, 0, null, 0, D3D11.D3D11_SDK_VERSION, &wanted, &chain, &device, null, &context);
        if (result.Value < 0) Environment.Exit(result.Value);
        long frozen = Clock.Now / Clock.Seconds(10);
        float* color = stackalloc float[] { 0, 0.3f, 0.5f, 1 };
        for (int i = 0; !_stop; i++)
        {
            ID3D11Texture2D* picture;
            ID3D11RenderTargetView* view;
            chain->GetBuffer(0, Win32.__uuidof<ID3D11Texture2D>(), (void**)&picture);
            device->CreateRenderTargetView((ID3D11Resource*)picture, null, &view);
            color[0] = i % 100 / 100f;
            context->ClearRenderTargetView(view, color);
            view->Release();
            picture->Release();
            if (Clock.Now / Clock.Seconds(10) is var now && now != frozen)
            {
                frozen = now;
                Thread.Sleep(FreezeMs);
            }
            chain->Present(0, 0);
            Thread.Sleep(8);
        }
    }

    protected override nint? OnMessage(uint message, nuint wParam, nint lParam)
    {
        if (message is not (WM.WM_CLOSE or WM.WM_DESTROY)) return null;
        _stop = true;
        Quit();
        return 0;
    }
}
