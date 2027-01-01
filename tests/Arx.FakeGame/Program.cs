using System.Runtime.InteropServices;
using Arx.Core.Util;
using Arx.Windows.Shell;
using TerraFX.Interop.Windows;
using Win32 = TerraFX.Interop.Windows.Windows;

// Faux jeu : chaque image porte l'heure de l'horloge du PC, en code-barres. En relisant un clip,
// le test sait à la milliseconde près ce qui a été enregistré.
Win32.SetProcessDpiAwarenessContext((DPI_AWARENESS_CONTEXT)(-4));
Win32.timeBeginPeriod(1);

// « --son » : bip à chaque seconde entière de l'horloge. « --discord » : son seul, décalé d'une demi-seconde.
bool chat = args.Contains("--discord");
using var tone = args.Contains("--son") ? new TonePlayer(1000, 0) : chat ? new TonePlayer(2500, 0.5) : null;
if (chat)
{
    Thread.Sleep(Timeout.Infinite);
    return;
}
using MessageWindow window = args.Contains("--direct3d") ? new DirectGame() : new GameWindow();
MessageWindow.RunLoop();

internal sealed unsafe class GameWindow : MessageWindow
{
    public const int Width = 960, Height = 540, Bits = 24, BlockSize = 40, Row = 8;
    private readonly HDC _memory;
    private readonly HBITMAP _bitmap;
    private readonly uint* _pixels;

    public GameWindow() : base("ArxFauxJeu", WS.WS_OVERLAPPED | WS.WS_CAPTION | WS.WS_SYSMENU, 0)
    {
        RECT area = new() { right = Width, bottom = Height };
        Win32.AdjustWindowRectEx(&area, WS.WS_OVERLAPPED | WS.WS_CAPTION | WS.WS_SYSMENU, BOOL.FALSE, 0);
        Win32.SetWindowPos(Handle, HWND.NULL, 10, 10, area.right - area.left, area.bottom - area.top, SWP.SWP_NOZORDER);
        fixed (char* title = "ARX faux jeu") Win32.SetWindowTextW(Handle, title);

        HDC screen = Win32.GetDC(HWND.NULL);
        _memory = Win32.CreateCompatibleDC(screen);
        Win32.ReleaseDC(HWND.NULL, screen);
        BITMAPINFO info = default;
        info.bmiHeader = new BITMAPINFOHEADER { biSize = (uint)sizeof(BITMAPINFOHEADER), biWidth = Width, biHeight = -Height, biPlanes = 1, biBitCount = 32 };
        void* bits;
        _bitmap = Win32.CreateDIBSection(_memory, &info, 0, &bits, HANDLE.NULL, 0);
        _pixels = (uint*)bits;
        Win32.SelectObject(_memory, _bitmap);

        Win32.ShowWindow(Handle, SW.SW_SHOW);
        Win32.SetForegroundWindow(Handle);
        Win32.SetTimer(Handle, 1, 10, null);
    }

    private void Paint()
    {
        long milliseconds = Clock.Now / Clock.TicksPerMillisecond & (1 << Bits) - 1;
        int phase = (int)(milliseconds / 4);
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
                _pixels[y * Width + x] = (uint)((x + phase & 255) << 16 | (y + phase / 2 & 255) << 8 | 0x40);

        // Deux rangées : le code, puis son inverse. Une image déchirée ou mal lue est rejetée.
        for (int bit = 0; bit < Bits; bit++)
        {
            bool one = (milliseconds >> bit & 1) != 0;
            Block(bit, 0, one);
            Block(bit, 1, !one);
        }
        HDC dc = Win32.GetDC(Handle);
        Win32.BitBlt(dc, 0, 0, Width, Height, _memory, 0, 0, 0x00CC0020);
        Win32.ReleaseDC(Handle, dc);
    }

    private void Block(int bit, int row, bool white)
    {
        int left = bit * BlockSize, top = Row + row * BlockSize;
        for (int y = top; y < top + BlockSize; y++)
            new Span<uint>(_pixels + y * Width + left, BlockSize).Fill(white ? 0xFFFFFFu : 0u);
    }

    protected override nint? OnMessage(uint message, nuint wParam, nint lParam)
    {
        switch (message)
        {
            case WM.WM_TIMER:
                Paint();
                return 0;
            case WM.WM_CLOSE or WM.WM_DESTROY:
                Quit();
                return 0;
            default:
                return null;
        }
    }
}
