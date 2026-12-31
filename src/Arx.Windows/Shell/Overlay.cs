using System.Diagnostics;
using Arx.Core.Util;
using Arx.Windows.Graphics;
using TerraFX.Interop.Windows;

namespace Arx.Windows.Shell;

public enum OverlayTone { Progress, Success, Problem, Neutral }

/// <summary>
/// Petit message en haut à droite de l'écran du jeu. Invisible pour la souris, exclu des clips, et
/// n'existe que pendant son affichage.
/// </summary>
internal sealed unsafe class Overlay : MessageWindow
{
    private const nuint FrameTimer = 1;
    private const uint FrameMs = 15;
    private const uint ExcludeFromCapture = 0x11;
    private const double FadeIn = 0.16, FadeOut = 0.22;
    private const float Margin = 24;

    private readonly Stopwatch _clock = new();
    private string _text = "";
    private OverlayTone _tone;
    private double _visibleSeconds;
    private double _toneStart;
    private int _width, _height, _x, _y;
    private float _scale = 1;
    private Painter.TextFont? _font;
    private float _fontPixels;
    private HDC _dc;
    private HBITMAP _bitmap;
    private HGDIOBJ _previous;
    private (int Width, int Height) _surface;

    public Overlay() : base("ArxRewindOverlay", WS.WS_POPUP,
        WS.WS_EX_LAYERED | WS.WS_EX_TRANSPARENT | WS.WS_EX_TOPMOST | WS.WS_EX_NOACTIVATE | WS.WS_EX_TOOLWINDOW)
    {
        if (Win32.SetWindowDisplayAffinity(Handle, ExcludeFromCapture) == 0)
            Log.Warn("message", "Windows ne sait pas exclure le message de la capture : il peut apparaître dans les clips.");
    }

    public void Show(string text, OverlayTone tone, HMONITOR monitor, double seconds)
    {
        bool visible = _clock.IsRunning && _clock.Elapsed.TotalSeconds < _visibleSeconds;
        double now = visible ? _clock.Elapsed.TotalSeconds : 0;
        if (!visible) _clock.Restart();
        _text = text;
        _tone = tone;
        _toneStart = now;
        _visibleSeconds = now + seconds;
        Place(monitor == HMONITOR.NULL ? Displays.Primary : monitor);
        Render();
        Win32.ShowWindow(Handle, SW.SW_SHOWNOACTIVATE);
        Win32.SetWindowPos(Handle, HWND.HWND_TOPMOST, 0, 0, 0, 0, SWP.SWP_NOMOVE | SWP.SWP_NOSIZE | SWP.SWP_NOACTIVATE);
        Win32.SetTimer(Handle, FrameTimer, FrameMs, null);
    }

    private void Place(HMONITOR monitor)
    {
        uint dpiX = 96, dpiY = 96;
        Win32.GetDpiForMonitor(monitor, MONITOR_DPI_TYPE.MDT_EFFECTIVE_DPI, &dpiX, &dpiY);
        MONITORINFO info = default;
        info.cbSize = (uint)sizeof(MONITORINFO);
        Win32.GetMonitorInfoW(monitor, &info);

        _scale = dpiY / 96f;
        float pixels = OverlayLook.FontSize * _scale;
        if (_font is null || Math.Abs(pixels - _fontPixels) > 0.1f)
        {
            _font?.Dispose();
            _font = new Painter.TextFont(pixels, semibold: true);
            _fontPixels = pixels;
        }

        HDC screen = Win32.GetDC(HWND.NULL);
        using (var painter = new Painter(screen)) (_width, _height) = OverlayLook.Size(painter, _text, _font, _scale);
        Win32.ReleaseDC(HWND.NULL, screen);

        _x = info.rcMonitor.right - _width - (int)(Margin * _scale);
        _y = info.rcMonitor.top + (int)(Margin * _scale);
        EnsureSurface();
    }

    private void EnsureSurface()
    {
        if (_surface == (_width, _height)) return;
        ReleaseSurface();
        HDC screen = Win32.GetDC(HWND.NULL);
        _dc = Win32.CreateCompatibleDC(screen);
        Win32.ReleaseDC(HWND.NULL, screen);
        BITMAPINFO info = default;
        info.bmiHeader.biSize = (uint)sizeof(BITMAPINFOHEADER);
        info.bmiHeader.biWidth = _width;
        info.bmiHeader.biHeight = -_height;
        info.bmiHeader.biPlanes = 1;
        info.bmiHeader.biBitCount = 32;
        void* bits;
        _bitmap = Win32.CreateDIBSection(_dc, &info, 0, &bits, HANDLE.NULL, 0);
        _previous = Win32.SelectObject(_dc, _bitmap);
        _surface = (_width, _height);
    }

    private void ReleaseSurface()
    {
        if (_dc == HDC.NULL) return;
        Win32.SelectObject(_dc, _previous);
        Win32.DeleteObject(_bitmap);
        Win32.DeleteDC(_dc);
        _dc = HDC.NULL;
        _surface = default;
    }

    private void Render()
    {
        double time = _clock.Elapsed.TotalSeconds, tone = time - _toneStart, left = _visibleSeconds - time;
        double enter = OverlayLook.Ease(time / FadeIn), leave = OverlayLook.Ease(left / FadeOut);
        double opacity = Math.Min(enter, leave);

        using (var painter = new Painter(_dc))
        {
            OverlayLook.Draw(painter, _text, _font!, _tone, tone, _width, _height, _scale);
        }

        POINT position = new() { x = _x + (int)Math.Round((1 - enter) * 12 * _scale), y = _y }, origin = default;
        SIZE size = new() { cx = _width, cy = _height };
        var blend = new BLENDFUNCTION { SourceConstantAlpha = (byte)Math.Round(opacity * 255), AlphaFormat = 1 };
        Win32.UpdateLayeredWindow(Handle, HDC.NULL, &position, &size, _dc, &origin, 0, &blend, ULW.ULW_ALPHA);
    }

    /// <summary>Hors fondus et animations, l'image est fixe : inutile de la redessiner.</summary>
    private bool IsStill()
    {
        double time = _clock.Elapsed.TotalSeconds;
        return time > FadeIn + 0.05 && _visibleSeconds - time > FadeOut + 0.05 &&
               _tone != OverlayTone.Progress && time - _toneStart > 0.4;
    }

    protected override nint? OnMessage(uint message, nuint wParam, nint lParam)
    {
        if (message != WM.WM_TIMER || wParam != FrameTimer) return null;
        if (_clock.Elapsed.TotalSeconds >= _visibleSeconds) Hide();
        else if (!IsStill()) Render();
        return 0;
    }

    private void Hide()
    {
        Win32.KillTimer(Handle, FrameTimer);
        Win32.ShowWindow(Handle, SW.SW_HIDE);
        _clock.Reset();
        ReleaseSurface();
        _font?.Dispose();
        _font = null;
    }

    public override void Dispose()
    {
        Hide();
        base.Dispose();
    }
}
