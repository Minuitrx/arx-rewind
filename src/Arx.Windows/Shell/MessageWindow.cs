using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Arx.Core.Util;
using TerraFX.Interop.Windows;

namespace Arx.Windows.Shell;

/// <summary>
/// Une fenêtre Win32 et la file d'actions de son fil. Toutes ses méthodes, sauf <see cref="Post"/>,
/// s'appellent depuis le fil qui l'a créée.
/// </summary>
public abstract unsafe class MessageWindow : IDisposable
{
    private const uint RunActions = WM.WM_APP + 1;
    private static readonly ConcurrentDictionary<nint, MessageWindow> Windows = new();
    private readonly ConcurrentQueue<Action> _actions = new();

    protected MessageWindow(string className, uint style, uint extendedStyle)
    {
        HMODULE module = Win32.GetModuleHandleW(null);
        fixed (char* name = className)
        {
            var definition = new WNDCLASSEXW
            {
                cbSize = (uint)sizeof(WNDCLASSEXW), lpfnWndProc = &Procedure, hInstance = module, lpszClassName = name,
                hCursor = Win32.LoadCursorW(HINSTANCE.NULL, IDC.IDC_ARROW),
            };
            Win32.RegisterClassExW(&definition);
            Handle = Win32.CreateWindowExW(extendedStyle, name, name, style, 0, 0, 0, 0, HWND.NULL, HMENU.NULL, module, null);
        }
        if (Handle == HWND.NULL) throw new InvalidOperationException($"Fenêtre {className} non créée : erreur {Marshal.GetLastSystemError()}");
        Windows[(nint)Handle] = this;
    }

    public HWND Handle { get; }

    /// <summary>Exécute une action sur le fil de la fenêtre. Utilisable depuis n'importe quel fil.</summary>
    public void Post(Action action)
    {
        _actions.Enqueue(action);
        Win32.PostMessageW(Handle, RunActions, 0, 0);
    }

    /// <summary>Boucle de messages du fil courant, jusqu'à <see cref="Quit"/>.</summary>
    public static void RunLoop()
    {
        MSG message;
        while (Win32.GetMessageW(&message, HWND.NULL, 0, 0) > 0)
        {
            Win32.TranslateMessage(&message);
            Win32.DispatchMessageW(&message);
        }
    }

    public static void Quit() => Win32.PostQuitMessage(0);

    /// <summary>Traite un message, ou renvoie nul pour le comportement par défaut.</summary>
    protected abstract nint? OnMessage(uint message, nuint wParam, nint lParam);

    [UnmanagedCallersOnly]
    private static LRESULT Procedure(HWND window, uint message, WPARAM wParam, LPARAM lParam)
    {
        if (Windows.TryGetValue((nint)window, out var target))
        {
            try
            {
                if (message == RunActions)
                {
                    while (target._actions.TryDequeue(out var action)) action();
                    return 0;
                }
                if (target.OnMessage(message, wParam, lParam) is { } result) return result;
            }
            catch (Exception e)
            {
                Log.Error("fenêtre", $"Message 0x{message:X} mal traité", e);
                return 0;
            }
        }
        return Win32.DefWindowProcW(window, message, wParam, lParam);
    }

    public virtual void Dispose()
    {
        Windows.TryRemove((nint)Handle, out _);
        Win32.DestroyWindow(Handle);
        GC.SuppressFinalize(this);
    }
}
