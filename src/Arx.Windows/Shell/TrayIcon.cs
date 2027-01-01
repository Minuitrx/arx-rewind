using Arx.Core.Util;
using Microsoft.Win32;
using TerraFX.Interop.Windows;

namespace Arx.Windows.Shell;

public enum TrayState { Idle, Ready, Recording, Problem }

/// <summary>L'icône près de l'horloge. Dessinée à la taille exacte de l'écran, donc toujours nette.</summary>
internal sealed unsafe class TrayIcon : IDisposable
{
    public const uint CallbackMessage = WM.WM_APP + 2;
    internal const uint DarkRing = 0xFF1A1917;
    private const uint IconId = 1;
    private readonly HWND _owner;
    private HICON _icon;
    private TrayState _state;
    private string _tip = "";
    private bool _listening;
    private bool _added;

    public TrayIcon(HWND owner) => _owner = owner;

    public void Set(TrayState state, string tip, bool listening)
    {
        _listening = listening;
        _state = state;
        _tip = tip;
        Refresh(redraw: true);
    }

    /// <summary>À rappeler quand la barre des tâches redémarre.</summary>
    public void Restore()
    {
        _added = false;
        Refresh(redraw: true);
    }

    private void Refresh(bool redraw)
    {
        HICON old = default;
        if (redraw)
        {
            old = _icon;
            _icon = Draw(_state, _listening);
        }
        var data = Data();
        data.uFlags = NIF.NIF_ICON | NIF.NIF_MESSAGE | NIF.NIF_TIP | NIF.NIF_SHOWTIP;
        data.uCallbackMessage = CallbackMessage;
        data.hIcon = _icon;
        var target = new Span<char>(&data.szTip, 128);
        target.Clear();
        _tip.AsSpan(0, Math.Min(_tip.Length, 127)).CopyTo(target);

        if (_added && Win32.Shell_NotifyIconW(NIM.NIM_MODIFY, &data) == 0) _added = false;
        if (!_added)
        {
            _added = Win32.Shell_NotifyIconW(NIM.NIM_ADD, &data) != 0;
            data.uVersion = NOTIFYICON.NOTIFYICON_VERSION_4;
            if (_added) Win32.Shell_NotifyIconW(NIM.NIM_SETVERSION, &data);
            else Log.Warn("icône", "La barre des tâches n'est pas prête, nouvel essai à son démarrage.");
        }
        if (old != HICON.NULL) Win32.DestroyIcon(old);
    }

    private NOTIFYICONDATAW Data()
    {
        NOTIFYICONDATAW data = default;
        data.cbSize = (uint)sizeof(NOTIFYICONDATAW);
        data.hWnd = _owner;
        data.uID = IconId;
        return data;
    }

    private static HICON Draw(TrayState state, bool listening)
    {
        int size = Win32.GetSystemMetricsForDpi(SM.SM_CXSMICON, Win32.GetDpiForSystem());
        uint ring = UsesLightTaskbar() ? DarkRing : Palette.OffWhite;
        return Painter.DrawIcon(size, (painter, s) => Paint(painter, s, state, ring, listening));
    }

    internal static void Paint(Painter painter, int s, TrayState state, uint ring, bool listening = false)
    {
        float center = s / 2f, radius = s * 0.36f, thickness = Math.Max(1.4f, s * 0.1f), dot = s * 0.155f;
        switch (state)
        {
            case TrayState.Idle:
                OrbitMark.Draw(painter, center, center, radius, thickness, dot, Palette.WithOpacity(ring, 0.55), Palette.WithOpacity(ring, 0.8));
                break;
            case TrayState.Ready:
                OrbitMark.Draw(painter, center, center, radius, thickness, dot, ring, Palette.Orange);
                break;
            case TrayState.Recording:
                painter.Arc(ring, thickness, center, center, radius, 0, 360);
                painter.Dot(Palette.Orange, center, center, s * 0.2f);
                break;
            default:
                painter.Arc(Palette.Orange, thickness, center, center, radius, 20, 120);
                painter.Arc(Palette.Orange, thickness, center, center, radius, 200, 120);
                break;
        }
        if (!listening) return;
        // Un micro dans l'angle : une capsule claire, cernée de noir pour rester lisible partout.
        float width = Math.Max(3, s * 0.2f), height = Math.Max(6, s * 0.42f), edge = Math.Max(1, s * 0.07f);
        float x = s - width - edge, y = s - height - edge;
        painter.RoundedBox(Palette.Black, Palette.Black, x - edge, y - edge, width + 2 * edge, height + 2 * edge, width / 2 + edge);
        painter.RoundedBox(Palette.OffWhite, Palette.OffWhite, x, y, width, height, width / 2);
    }

    private static bool UsesLightTaskbar()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("SystemUsesLightTheme") is 1;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        if (_added)
        {
            var data = Data();
            Win32.Shell_NotifyIconW(NIM.NIM_DELETE, &data);
        }
        if (_icon != HICON.NULL) Win32.DestroyIcon(_icon);
    }
}
