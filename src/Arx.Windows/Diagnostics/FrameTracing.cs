using System.Runtime.InteropServices;
using Arx.Core.Util;
using TerraFX.Interop.Windows;

namespace Arx.Windows.Diagnostics;

/// <summary>
/// Le droit de mesurer les images. Windows le réserve aux administrateurs et aux membres du groupe
/// « Utilisateurs du journal de performances ». L'application ne tourne jamais en administrateur :
/// elle demande une seule fois à entrer dans ce groupe.
/// </summary>
public static unsafe class FrameTracing
{
    private const int AlreadyMember = 1378, NotMember = 1377;

    public static bool Allowed =>
        IsMember(WELL_KNOWN_SID_TYPE.WinBuiltinPerfLoggingUsersSid) || IsMember(WELL_KNOWN_SID_TYPE.WinBuiltinAdministratorsSid);

    /// <summary>Identifiant Windows de la personne, à donner au programme lancé en administrateur : ce dernier tourne parfois sous un autre compte.</summary>
    public static string CurrentUser
    {
        get
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            return identity.User!.Value;
        }
    }

    private static bool IsMember(WELL_KNOWN_SID_TYPE group)
    {
        byte* sid = stackalloc byte[68];
        uint size = 68;
        BOOL member = default;
        return Win32.CreateWellKnownSid(group, null, sid, &size) && Win32.CheckTokenMembership(HANDLE.NULL, sid, &member) && member;
    }

    /// <summary>Ajoute ou retire quelqu'un du groupe. Demande les droits d'administrateur.</summary>
    public static bool Change(string user, bool allow)
    {
        void* person;
        fixed (char* text = user)
            if (!Win32.ConvertStringSidToSidW(text, &person)) return false;
        try
        {
            byte* sid = stackalloc byte[68];
            uint size = 68, length = 256, domainLength = 256;
            char* name = stackalloc char[256], domain = stackalloc char[256];
            SID_NAME_USE use;
            // Le nom du groupe change avec la langue de Windows, pas son identifiant.
            if (!Win32.CreateWellKnownSid(WELL_KNOWN_SID_TYPE.WinBuiltinPerfLoggingUsersSid, null, sid, &size) ||
                !Win32.LookupAccountSidW(null, sid, name, &length, domain, &domainLength, &use)) return false;
            uint result = allow ? NativeMethods.NetLocalGroupAddMembers(null, name, 0, &person, 1) : NativeMethods.NetLocalGroupDelMembers(null, name, 0, &person, 1);
            Log.Info("fluidité", $"{(allow ? "Ajout au" : "Retrait du")} groupe « {new string(name)} » : code {result}");
            return result == 0 || result == (allow ? AlreadyMember : NotMember);
        }
        finally
        {
            Win32.LocalFree((HLOCAL)person);
        }
    }

    /// <summary>Arrête une session de traçage de Windows par son nom. Elle survivrait à un programme tué.</summary>
    public static uint Stop(string session)
    {
        const int header = 120, text = 1024;
        byte* properties = stackalloc byte[header + 2 * text];
        new Span<byte>(properties, header + 2 * text).Clear();
        *(uint*)properties = header + 2 * text;
        *(uint*)(properties + 112) = header + text;
        *(uint*)(properties + 116) = header;
        return NativeMethods.ControlTraceW(0, session, properties, 1);
    }
}
