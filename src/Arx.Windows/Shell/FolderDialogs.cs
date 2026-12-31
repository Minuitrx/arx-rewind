using Arx.Core.Util;
using TerraFX.Interop.Windows;

namespace Arx.Windows.Shell;

public static unsafe class FolderDialogs
{
    /// <summary>Ouvre le sélecteur de dossier de Windows. Nul si l'utilisateur annule.</summary>
    public static string? Pick(HWND owner, string title)
    {
        using ComPtr<IFileOpenDialog> dialog = default;
        Guid type = CLSID.CLSID_FileOpenDialog;
        var created = Win32.CoCreateInstance(&type, null, (uint)CLSCTX.CLSCTX_INPROC_SERVER, Win32.__uuidof<IFileOpenDialog>(), (void**)dialog.GetAddressOf());
        if (created.Value < 0)
        {
            Log.Warn("dossier", $"Sélecteur indisponible : 0x{created.Value:X8}");
            return null;
        }
        uint options;
        dialog.Get()->GetOptions(&options);
        dialog.Get()->SetOptions(options | (uint)(FILEOPENDIALOGOPTIONS.FOS_PICKFOLDERS | FILEOPENDIALOGOPTIONS.FOS_FORCEFILESYSTEM));
        fixed (char* text = title) dialog.Get()->SetTitle(text);
        Win32.SetForegroundWindow(owner);
        if (dialog.Get()->Show(owner).Value < 0) return null;
        using ComPtr<IShellItem> item = default;
        if (dialog.Get()->GetResult(item.GetAddressOf()).Value < 0) return null;
        char* path;
        if (item.Get()->GetDisplayName(SIGDN.SIGDN_FILESYSPATH, &path).Value < 0) return null;
        try { return new string(path); }
        finally { Win32.CoTaskMemFree(path); }
    }

    public static void Open(string folder)
    {
        fixed (char* verb = "open", path = folder)
        {
            nint result = (nint)Win32.ShellExecuteW(HWND.NULL, verb, path, null, null, SW.SW_SHOWNORMAL);
            if (result <= 32) Log.Warn("dossier", $"Ouverture impossible ({result}) : {folder}");
        }
    }

    /// <summary>Met un fichier à la corbeille. Windows prévient s'il est trop gros pour y tenir.</summary>
    public static bool Recycle(string file)
    {
        fixed (char* path = file + '\0')
        {
            SHFILEOPSTRUCTW operation = new()
            {
                wFunc = 3, // supprimer
                pFrom = path,
                fFlags = 0x0040 | 0x0010 | 0x0004 | 0x4000, // corbeille, sans question, sans fenêtre, sauf perte définitive
            };
            int result = Win32.SHFileOperationW(&operation);
            if (result != 0) Log.Warn("corbeille", $"Refusé ({result}) : {file}");
            return result == 0 && operation.fAnyOperationsAborted == 0;
        }
    }

    /// <summary>Ouvre l'explorateur avec le fichier sélectionné.</summary>
    public static void Reveal(string file)
    {
        ITEMIDLIST* item;
        fixed (char* path = file)
            if (Win32.SHParseDisplayName(path, null, &item, 0, null).Value < 0) return;
        Win32.SHOpenFolderAndSelectItems(item, 0, null, 0);
        Win32.CoTaskMemFree(item);
    }
}
