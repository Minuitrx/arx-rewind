using System.Runtime.InteropServices;
using TerraFX.Interop.Windows;

namespace Arx.Windows.Shell;

/// <summary>Un menu natif de Windows, clair ou sombre selon le système.</summary>
public sealed unsafe class PopupMenu
{
    private readonly HMENU _menu = Win32.CreatePopupMenu();
    private readonly List<Action> _actions;

    public PopupMenu() : this([]) { }

    private PopupMenu(List<Action> actions) => _actions = actions;

    public PopupMenu Item(string text, Action action, bool isChecked = false, bool enabled = true, bool isDefault = false)
    {
        _actions.Add(action);
        uint id = (uint)_actions.Count;
        uint flags = MF.MF_STRING | (isChecked ? MF.MF_CHECKED : 0u) | (enabled ? 0u : (uint)MF.MF_GRAYED);
        Append(flags, id, text);
        if (isDefault) Win32.SetMenuDefaultItem(_menu, id, 0);
        return this;
    }

    public PopupMenu Label(string text)
    {
        Append(MF.MF_STRING | MF.MF_GRAYED, 0, text);
        return this;
    }

    public PopupMenu Separator()
    {
        Win32.AppendMenuW(_menu, MF.MF_SEPARATOR, 0, null);
        return this;
    }

    public PopupMenu Submenu(string text, Action<PopupMenu> fill)
    {
        var child = new PopupMenu(_actions);
        fill(child);
        Append(MF.MF_POPUP, (nuint)(nint)child._menu, text);
        return this;
    }

    private void Append(uint flags, nuint id, string text)
    {
        // Un « & » dans un nom de jeu soulignerait la lettre suivante.
        fixed (char* characters = text.Replace("&", "&&")) Win32.AppendMenuW(_menu, flags, id, characters);
    }

    /// <summary>Affiche le menu et exécute le choix. Bloque le fil appelant pendant l'affichage.</summary>
    public void Show(HWND owner, int x, int y)
    {
        // Sans fenêtre au premier plan, le menu resterait ouvert après un clic ailleurs.
        Win32.SetForegroundWindow(owner);
        int choice = Win32.TrackPopupMenuEx(_menu, TPM.TPM_RETURNCMD | TPM.TPM_RIGHTBUTTON | TPM.TPM_BOTTOMALIGN, x, y, owner, null);
        Win32.PostMessageW(owner, WM.WM_NULL, 0, 0);
        Win32.DestroyMenu(_menu);
        if (choice > 0 && choice <= _actions.Count) _actions[choice - 1]();
    }

    /// <summary>
    /// Autorise les menus sombres. Windows n'offre pas de fonction officielle pour les menus natifs :
    /// celle-ci est appelée si elle existe, sinon les menus restent clairs.
    /// </summary>
    public static void AllowDarkMode()
    {
        const int setPreferredAppMode = 135, flushMenuThemes = 136, allowDark = 1;
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18362)) return;
        HMODULE module;
        fixed (char* name = "uxtheme.dll") module = Win32.LoadLibraryExW(name, HANDLE.NULL, 0x800);
        if (module == HMODULE.NULL) return;
        var set = (delegate* unmanaged<int, int>)(void*)NativeLibraryExport(module, setPreferredAppMode);
        var flush = (delegate* unmanaged<void>)(void*)NativeLibraryExport(module, flushMenuThemes);
        if (set == null || flush == null) return;
        set(allowDark);
        flush();

        static nint NativeLibraryExport(HMODULE module, int ordinal) => (nint)(void*)Win32.GetProcAddress(module, (sbyte*)ordinal);
    }
}
