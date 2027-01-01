namespace Arx.Agent;

internal static class StartArguments
{
    /// <summary>Lancement par Windows : aucune fenêtre ni message.</summary>
    public const string Quiet = "--demarrage";
    public const string Quit = "--quitter";
    public const string Clip = "--clip";

    /// <summary>Lancés en administrateur, suivis de l'identifiant Windows de la personne.</summary>
    public const string AllowFrames = "--autoriser-fps";
    public const string ForbidFrames = "--retirer-fps";
}
