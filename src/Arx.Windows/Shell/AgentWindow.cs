using Arx.Core.Voice;
using TerraFX.Interop.Windows;

namespace Arx.Windows.Shell;

public enum AgentCommand { Show = 1, Quit = 2, Clip = 3, Reload = 4, ExportLogs = 5, Measure = 6 }

public enum VoiceStatus { Off, Listening, NoMicrophone, Failed }

/// <summary>
/// Fenêtre invisible du fil d'interface : icône, menu, messages à l'écran et commandes envoyées par
/// un second lancement de l'application.
/// </summary>
public sealed unsafe class AgentWindow : MessageWindow
{
    private const string ClassName = "ArxRewindAgent";
    private const nuint TickTimer = 1;
    private const uint NotifySelect = WM.WM_USER, NotifyKeySelect = WM.WM_USER + 1;
    private const nuint ResumeAutomatic = 0x12;
    private static readonly uint TaskbarCreated = Register("TaskbarCreated");
    private static readonly uint CommandMessage = Register("ArxRewindCommand");
    private const uint AbortIfHung = 2;
    private static readonly uint PlayingMessage = Register("ArxRewindPlaying");
    private static readonly uint VoiceMessage = Register("ArxRewindVoice");
    private static readonly uint VoiceStatusMessage = Register("ArxRewindVoiceStatus");

    private readonly TrayIcon _tray;
    private readonly Overlay _overlay;
    private TrayState _state;
    private string _tip = "ARX REWIND";
    private bool _listening;
    private bool _menuOpen;

    public AgentWindow() : base(ClassName, WS.WS_POPUP, WS.WS_EX_TOOLWINDOW)
    {
        _tray = new TrayIcon(Handle);
        _overlay = new Overlay();
        // Un agent lancé en administrateur doit encore entendre une commande envoyée sans droits élevés.
        Win32.ChangeWindowMessageFilterEx(Handle, CommandMessage, 1, null);
        Win32.ChangeWindowMessageFilterEx(Handle, VoiceMessage, 1, null);
        Win32.ChangeWindowMessageFilterEx(Handle, PlayingMessage, 1, null);
        Win32.ChangeWindowMessageFilterEx(Handle, VoiceStatusMessage, 1, null);
        Win32.ChangeWindowMessageFilterEx(Handle, TaskbarCreated, 1, null);
    }

    public Func<PopupMenu>? BuildMenu { get; set; }

    /// <summary>Un jeu est-il en cours ? L'interface le demande avant une analyse lourde.</summary>
    public Func<bool>? Playing { get; set; }
    public event Action<AgentCommand>? CommandReceived;

    /// <summary>Commande vocale, et l'instant où la phrase a commencé.</summary>
    public event Action<VoiceCommand, long>? VoiceReceived;
    public event Action<VoiceStatus>? VoiceStatusReceived;
    public event Action? TrayClicked;
    public event Action? Tick;
    public event Action? Resumed;
    public event Action? DisplayChanged;
    public event Action? SessionEnding;

    /// <summary>Transmet une commande à l'agent déjà lancé. Faux s'il est introuvable.</summary>
    public static bool Send(AgentCommand command) => Send(CommandMessage, (nuint)command, 0);

    public static bool SendVoice(VoiceCommand command, long startTicks) => Send(VoiceMessage, command.Pack(), (nint)startTicks);

    public static bool SendVoice(VoiceStatus status) => Send(VoiceStatusMessage, (nuint)status, 0);

    /// <summary>Vrai si l'agent voit un jeu en cours. Faux s'il ne répond pas.</summary>
    public static bool IsPlaying()
    {
        HWND window;
        fixed (char* name = ClassName) window = Win32.FindWindowW(name, null);
        nuint answer = 0;
        return window != HWND.NULL && Win32.SendMessageTimeoutW(window, PlayingMessage, 0, 0, AbortIfHung, 1000, &answer) != 0 && answer == 1;
    }

    private static bool Send(uint message, nuint wParam, nint lParam)
    {
        HWND window;
        fixed (char* name = ClassName) window = Win32.FindWindowW(name, null);
        return window != HWND.NULL && Win32.PostMessageW(window, message, wParam, lParam) != 0;
    }

    private static uint Register(string name)
    {
        fixed (char* text = name) return Win32.RegisterWindowMessageW(text);
    }

    /// <param name="listening">Ajoute le signe du micro : la commande vocale écoute.</param>
    public void SetTray(TrayState state, string tip, bool listening)
    {
        if (state == _state && tip == _tip && listening == _listening) return;
        _listening = listening;
        _state = state;
        _tip = tip;
        _tray.Set(state, tip, listening);
    }

    public void ShowTray() => _tray.Set(_state, _tip, _listening);

    public void StartTicking(uint milliseconds) => Win32.SetTimer(Handle, TickTimer, milliseconds, null);

    public void ShowMessage(string text, OverlayTone tone, HMONITOR monitor, double seconds) => _overlay.Show(text, tone, monitor, seconds);

    private void OpenMenu(int x, int y)
    {
        if (_menuOpen || BuildMenu is null) return;
        _menuOpen = true;
        try { BuildMenu().Show(Handle, x, y); }
        finally { _menuOpen = false; }
    }

    protected override nint? OnMessage(uint message, nuint wParam, nint lParam)
    {
        if (message == TaskbarCreated)
        {
            _tray.Restore();
            return 0;
        }
        if (message == CommandMessage)
        {
            CommandReceived?.Invoke((AgentCommand)wParam);
            return 0;
        }
        if (message == PlayingMessage) return Playing?.Invoke() == true ? 1 : 0;
        if (message == VoiceMessage)
        {
            if (VoiceCommand.Unpack(wParam) is { } heard) VoiceReceived?.Invoke(heard, lParam);
            return 0;
        }
        if (message == VoiceStatusMessage)
        {
            if (Enum.IsDefined((VoiceStatus)wParam)) VoiceStatusReceived?.Invoke((VoiceStatus)wParam);
            return 0;
        }
        switch (message)
        {
            case TrayIcon.CallbackMessage:
                uint notification = (uint)lParam & 0xFFFF;
                if (notification is NotifySelect or NotifyKeySelect) TrayClicked?.Invoke();
                else if (notification is WM.WM_CONTEXTMENU)
                    OpenMenu((short)(wParam & 0xFFFF), (short)(wParam >> 16 & 0xFFFF));
                return 0;
            case WM.WM_TIMER when wParam == TickTimer:
                Tick?.Invoke();
                return 0;
            case WM.WM_SETTINGCHANGE:
                _tray.Set(_state, _tip, _listening);
                return 0;
            case WM.WM_DISPLAYCHANGE:
                _tray.Set(_state, _tip, _listening);
                DisplayChanged?.Invoke();
                return 0;
            case WM.WM_POWERBROADCAST when wParam == ResumeAutomatic:
                Resumed?.Invoke();
                return 1;
            case WM.WM_QUERYENDSESSION:
                return 1;
            case WM.WM_ENDSESSION when wParam != 0:
                SessionEnding?.Invoke();
                return 0;
            default:
                return null;
        }
    }

    public override void Dispose()
    {
        _overlay.Dispose();
        _tray.Dispose();
        base.Dispose();
    }
}
