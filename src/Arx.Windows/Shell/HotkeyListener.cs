using System.Runtime.InteropServices;
using Arx.Core.Input;
using Arx.Core.Util;
using TerraFX.Interop.Windows;

namespace Arx.Windows.Shell;

/// <summary>
/// Écoute le clavier de deux façons à la fois : raccourci déclaré à Windows et Raw Input. Si l'une
/// est bloquée par un autre logiciel ou par le jeu, l'autre prend l'appui. Son fil ne fait rien d'autre.
/// </summary>
public sealed unsafe class HotkeyListener : IDisposable
{
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new();
    private ListenerWindow? _window;
    private HotkeyMap _map;

    public HotkeyListener(HotkeyMap map)
    {
        _map = map;
        _thread = new Thread(Run) { Name = "ARX raccourcis", IsBackground = true, Priority = ThreadPriority.Highest };
    }

    /// <summary>Action et instant réel de l'appui. Appelé sur le fil des raccourcis : rester bref.</summary>
    public event Action<HotkeyAction, long>? Pressed;

    public void Start()
    {
        _thread.Start();
        _ready.Wait(TimeSpan.FromSeconds(5));
    }

    public void SetMap(HotkeyMap map)
    {
        _map = map;
        _window?.Post(() => _window.Apply(map));
    }

    /// <summary>Attend la prochaine touche. Rend nul si l'utilisateur annule ou ne fait rien.</summary>
    public void LearnKey(Action<Hotkey?> done) => _window?.Post(() => _window.Learn(done));

    private void Run()
    {
        try
        {
            using var window = new ListenerWindow((action, ticks) => Pressed?.Invoke(action, ticks));
            _window = window;
            window.Apply(_map);
            _ready.Set();
            MessageWindow.RunLoop();
        }
        catch (Exception e)
        {
            Log.Error("raccourcis", "Écoute du clavier interrompue", e);
        }
        finally
        {
            _window = null;
            _ready.Set();
        }
    }

    public void Dispose()
    {
        _window?.Post(MessageWindow.Quit);
        if (_thread.IsAlive) _thread.Join(TimeSpan.FromSeconds(3));
    }

    private sealed class ListenerWindow : MessageWindow
    {
        private const int EscapeKey = 0x1B;
        private const nuint LearnTimer = 1, RegisterTimer = 2;
        private const uint LearnTimeoutMs = 10_000, RegisterDelayMs = 700;
        private const int FirstHotkeyId = 100;

        private readonly Action<HotkeyAction, long> _pressed;
        private readonly PressFilter _filter = new();
        private readonly KeyTracker _tracker = new();
        private readonly List<HotkeyAction> _registered = [];
        private HotkeyMap? _map;
        private Action<Hotkey?>? _learning;

        public ListenerWindow(Action<HotkeyAction, long> pressed) : base("ArxRewindKeys", 0, 0)
        {
            _pressed = pressed;
            var device = new RAWINPUTDEVICE { usUsagePage = 1, usUsage = 6, dwFlags = RIDEV.RIDEV_INPUTSINK, hwndTarget = Handle };
            if (Win32.RegisterRawInputDevices(&device, 1, (uint)sizeof(RAWINPUTDEVICE)) == 0)
                Log.Warn("raccourcis", $"Raw Input indisponible (erreur {Marshal.GetLastSystemError()}) : une seule écoute active.");
        }

        public void Apply(HotkeyMap map)
        {
            _map = map;
            Unregister();
            if (_learning is null) Register();
        }

        private void Register()
        {
            if (_map is null || _registered.Count > 0) return;
            var refused = new List<Hotkey>();
            foreach (var (hotkey, action) in _map.Registrations())
            {
                int id = FirstHotkeyId + _registered.Count;
                _registered.Add(action);
                uint modifiers = (uint)hotkey.Modifiers | MOD.MOD_NOREPEAT;
                if (Win32.RegisterHotKey(Handle, id, modifiers, (uint)hotkey.Key) == 0) refused.Add(hotkey);
            }
            Log.Info("raccourcis", $"Clip : {_map.Clip}. {_registered.Count - refused.Count} combinaisons déclarées à Windows.");
            if (refused.Count > 0)
                Log.Warn("raccourcis", $"Déjà prises par un autre logiciel : {string.Join(", ", refused)}. Raw Input les couvre.");
        }

        private void Unregister()
        {
            for (int i = 0; i < _registered.Count; i++) Win32.UnregisterHotKey(Handle, FirstHotkeyId + i);
            _registered.Clear();
        }

        public void Learn(Action<Hotkey?> done)
        {
            _learning?.Invoke(null);
            _learning = done;
            Unregister();
            Win32.SetTimer(Handle, LearnTimer, LearnTimeoutMs, null);
        }

        private void FinishLearning(Hotkey? hotkey)
        {
            var done = _learning;
            _learning = null;
            Win32.KillTimer(Handle, LearnTimer);
            // La touche est encore enfoncée : l'inscrire tout de suite déclencherait un clip.
            Win32.SetTimer(Handle, RegisterTimer, RegisterDelayMs, null);
            done?.Invoke(hotkey);
        }

        protected override nint? OnMessage(uint message, nuint wParam, nint lParam)
        {
            switch (message)
            {
                case WM.WM_HOTKEY:
                    int index = (int)wParam - FirstHotkeyId;
                    if (index >= 0 && index < _registered.Count) Announce(_registered[index], PressSource.Registered);
                    return 0;
                case WM.WM_INPUT:
                    ReadKeyboard((HRAWINPUT)lParam);
                    return null;
                case WM.WM_TIMER when wParam == LearnTimer:
                    FinishLearning(null);
                    return 0;
                case WM.WM_TIMER when wParam == RegisterTimer:
                    Win32.KillTimer(Handle, RegisterTimer);
                    if (_learning is null) Register();
                    return 0;
                default:
                    return null;
            }
        }

        private void ReadKeyboard(HRAWINPUT handle)
        {
            RAWINPUT input;
            uint size = (uint)sizeof(RAWINPUT);
            uint read = Win32.GetRawInputData(handle, RID.RID_INPUT, &input, &size, (uint)sizeof(RAWINPUTHEADER));
            if (read == uint.MaxValue || input.header.dwType != RIM.RIM_TYPEKEYBOARD) return;

            int key = input.data.keyboard.VKey;
            if (key is 0 or 255) return;
            if ((input.data.keyboard.Flags & RI.RI_KEY_BREAK) != 0)
            {
                _tracker.OnUp(key);
                return;
            }
            if (!_tracker.OnDown(key, Win32.GetMessageTime() & 0xFFFFFFFFL)) return;

            if (_learning is not null)
            {
                if (key == EscapeKey) FinishLearning(null);
                else if (!Hotkey.IsModifierKey(key)) FinishLearning(new Hotkey(CurrentModifiers(), key));
                return;
            }
            if (_registered.Count == 0) return;
            if (_map?.Match(CurrentModifiers(), key) is { } action) Announce(action, PressSource.Raw);
        }

        private void Announce(HotkeyAction action, PressSource source)
        {
            uint age = Win32.GetTickCount() - (uint)Win32.GetMessageTime();
            long pressed = Clock.Now - (age < 60_000 ? age * Clock.TicksPerMillisecond : 0);
            if (_filter.Accept(action, source, Environment.TickCount64)) _pressed(action, pressed);
        }

        private static Modifiers CurrentModifiers()
        {
            var modifiers = Modifiers.None;
            if (IsDown(VK.VK_MENU)) modifiers |= Modifiers.Alt;
            if (IsDown(VK.VK_CONTROL)) modifiers |= Modifiers.Ctrl;
            if (IsDown(VK.VK_SHIFT)) modifiers |= Modifiers.Shift;
            if (IsDown(VK.VK_LWIN) || IsDown(VK.VK_RWIN)) modifiers |= Modifiers.Win;
            return modifiers;

            static bool IsDown(int key) => (Win32.GetAsyncKeyState(key) & 0x8000) != 0;
        }

        public override void Dispose()
        {
            Unregister();
            base.Dispose();
        }
    }
}
