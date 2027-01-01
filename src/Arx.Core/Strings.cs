using Arx.Core.Config;

namespace Arx.Core;

/// <summary>Tous les textes affichés par l'agent, en français et en anglais.</summary>
public sealed class Strings
{
    private readonly bool _french;

    private Strings(bool french) => _french = french;

    public static Strings For(UiLanguage language, bool systemIsFrench) =>
        new(language == UiLanguage.French || (language == UiLanguage.Auto && systemIsFrench));

    public bool IsFrench => _french;

    private string T(string fr, string en) => _french ? fr : en;

    // Zone de notification
    public string TipIdle => T("ARX REWIND · en attente d'un jeu", "ARX REWIND · waiting for a game");
    public string TipCapturing(string game) => T($"ARX REWIND · prêt sur {game}", $"ARX REWIND · ready on {game}");
    public string TipRecording(string game) => T($"ARX REWIND · enregistre {game}", $"ARX REWIND · recording {game}");
    public string TipListening(string tip) => tip + T(" · micro à l'écoute", " · microphone listening");
    public string TipProblem => T("ARX REWIND · la capture a un problème", "ARX REWIND · capture problem");

    // Menu
    public string MenuClip(string key) => T($"Garder les dernières secondes\t{key}", $"Keep the last seconds\t{key}");
    public string MenuStartRecording(string key) => T($"Démarrer un enregistrement\t{key}", $"Start recording\t{key}");
    public string MenuStopRecording(string key) => T($"Arrêter l'enregistrement\t{key}", $"Stop recording\t{key}");
    public string MenuScreenshot(string key) => T($"Capture d'écran\t{key}", $"Screenshot\t{key}");
    public string MenuOpenInterface => T("Ouvrir ARX REWIND", "Open ARX REWIND");
    public string MenuOpenFolder => T("Ouvrir le dossier des clips", "Open the clips folder");
    public string InterfaceFailed => T("Impossible d'ouvrir la fenêtre", "Could not open the window");
    public string StorageFull => T("Limite d'espace atteinte. Il ne reste que des clips récents ou protégés.", "Storage limit reached. Only recent or protected clips are left.");
    public string MenuDuration => T("Durée des clips", "Clip length");
    public string MenuVideo => T("Vidéo", "Video");
    public string MenuQuality => T("Qualité", "Quality");
    public string MenuResolution => T("Résolution maximale", "Maximum resolution");
    public string MenuFps => T("Images par seconde", "Frames per second");
    public string MenuCodec => T("Format", "Format");
    public string MenuEncoder => T("Encodeur", "Encoder");
    public string MenuBuffer => T("Stockage du tampon", "Buffer storage");
    public string MenuTarget => T("Image capturée", "Captured image");
    public string MenuAudio => T("Son", "Sound");
    public string AudioGame => T("Son du jeu", "Game sound");
    public string AudioMicrophone => T("Mon micro", "My microphone");
    public string AudioChat => T("Discord, sur sa propre piste", "Discord, on its own track");
    public string AudioNoise => T("Réduire le bruit de fond du micro", "Reduce microphone background noise");
    public string VoiceOption => T("Commande vocale, pendant les parties", "Voice commands, while playing");
    public string MenuGames => T("Jeux", "Games");
    public string MenuShortcuts => T("Raccourcis", "Shortcuts");
    public string MenuFeedback => T("Confirmations", "Confirmations");
    public string MenuGeneral => T("Général", "General");
    public string MenuLanguage => T("Langue", "Language");
    public string MenuHelp => T("Aide et diagnostic", "Help and diagnostics");
    public string MenuQuit => T("Quitter", "Quit");
    public string MenuVersion(string version) => $"ARX REWIND {version}";

    public string Seconds(int seconds) => seconds < 60 ? $"{seconds} s" : seconds % 60 == 0 ? $"{seconds / 60} min" : $"{seconds / 60} min {seconds % 60} s";
    public string QualityName(VideoQuality quality, double megabits) => quality switch
    {
        VideoQuality.Light => T($"Légère ({megabits:0} Mbit/s)", $"Light ({megabits:0} Mbit/s)"),
        VideoQuality.Standard => T($"Standard ({megabits:0} Mbit/s)", $"Standard ({megabits:0} Mbit/s)"),
        VideoQuality.High => T($"Élevée ({megabits:0} Mbit/s)", $"High ({megabits:0} Mbit/s)"),
        _ => T($"Maximale ({megabits:0} Mbit/s)", $"Maximum ({megabits:0} Mbit/s)"),
    };
    public string ResolutionName(int maxHeight) => maxHeight == 0 ? T("Taille du jeu", "Game size") : $"{maxHeight}p";
    public string EncoderName(EncoderChoice choice) => choice switch
    {
        EncoderChoice.Auto => T("Automatique", "Automatic"),
        EncoderChoice.Amf => "AMD (AMF)",
        EncoderChoice.Nvenc => "NVIDIA (NVENC)",
        EncoderChoice.Qsv => "Intel (Quick Sync)",
        _ => T("Processeur (plus lourd)", "Processor (heavier)"),
    };
    public string BufferName(BufferMode mode) => mode == BufferMode.Disk
        ? T("Disque (peu de RAM)", "Disk (low RAM)")
        : T("Mémoire vive (aucune écriture disque)", "RAM (no disk writes)");
    public string TargetName(CaptureTarget target) => target switch
    {
        CaptureTarget.Auto => T("Automatique", "Automatic"),
        CaptureTarget.Window => T("Fenêtre du jeu seulement", "Game window only"),
        _ => T("Écran entier", "Entire screen"),
    };
    public string DesktopName => T("Bureau", "Desktop");
    public string CaptureDesktop => T("Capturer aussi le bureau", "Also capture the desktop");
    public string CaptureCursor => T("Afficher la souris", "Show the mouse cursor");
    public string AddGame(string exe) => T($"Traiter {exe} comme un jeu", $"Treat {exe} as a game");
    public string IgnoreGame(string game) => T($"Ne plus capturer {game}", $"Stop capturing {game}");
    public string ForgetGameChoices => T("Oublier mes choix de jeux", "Forget my game choices");
    public string NoRecentProgram => T("Aucun programme récent", "No recent program");
    public string ChangeClipKey(string key) => T($"Touche de clip : {key}", $"Clip key: {key}");
    public string ChangeRecordingKey(string key) => T($"Touche d'enregistrement : {key}", $"Recording key: {key}");
    public string ChangeScreenshotKey(string key) => T($"Touche de capture d'écran : {key}", $"Screenshot key: {key}");
    public string SoundOption => T("Son", "Sound");
    public string OverlayOption => T("Message à l'écran", "On-screen message");
    public string StartWithWindows => T("Lancer avec Windows", "Start with Windows");
    public string AutoUpdate => T("Mises à jour automatiques", "Automatic updates");
    public string CheckUpdate => T("Chercher une mise à jour", "Check for updates");
    public string InstallUpdate(string version) => T($"Installer la version {version} et relancer", $"Install version {version} and restart");
    public string ChooseFolder => T("Changer le dossier des clips…", "Change the clips folder…");
    public string ChooseFolderTitle => T("Où ranger tes clips ?", "Where should clips go?");
    public string LanguageAuto => T("Comme Windows", "Same as Windows");
    public string ExportLogs => T("Exporter les journaux", "Export logs");
    public string OpenLogs => T("Ouvrir le dossier des journaux", "Open the logs folder");
    public string Measure => T("Mesurer RAM et CPU", "Measure RAM and CPU");

    // Messages à l'écran
    public string ClipPressed => T("Clip en cours…", "Saving clip…");
    public string ClipSaved(int seconds) => T($"Clip enregistré · {Seconds(seconds)}", $"Clip saved · {Seconds(seconds)}");
    public string ClipRecovered => T("Clip récupéré après un arrêt brutal", "Clip recovered after a crash");
    public string ClipFallbackFolder => T("Dossier des clips inaccessible : clip placé dans le dossier de secours", "Clips folder unavailable: clip saved in the rescue folder");
    public string ClipFailed => T("Clip non enregistré", "Clip not saved");
    public string ClipFailedRetry => T("Clip non enregistré, nouvel essai au prochain lancement", "Clip not saved, will retry at next launch");
    public string NothingToClip => T("Rien à garder : aucun jeu n'est capturé", "Nothing to keep: no game is being captured");
    public string RecordingStarted => T("Enregistrement démarré", "Recording started");
    public string RecordingStopped(int seconds) => T($"Enregistrement terminé · {Seconds(seconds)}", $"Recording finished · {Seconds(seconds)}");
    public string RecordingFailed => T("L'enregistrement s'est arrêté sur une erreur", "Recording stopped on an error");
    public string RecordingNeedsGame => T("Lance un jeu pour enregistrer", "Start a game to record");
    public string ScreenshotSaved => T("Capture d'écran enregistrée", "Screenshot saved");
    public string ScreenshotFailed => T("Capture d'écran impossible", "Screenshot failed");
    public string GameReady(string key) => T($"Prêt · {key} pour garder un moment", $"Ready · {key} to keep a moment");
    /// <param name="frenchVoice">Langue écoutée, qui peut différer de celle des textes.</param>
    public string GameReadyVoice(string key, bool frenchVoice)
    {
        string phrase = frenchVoice ? "« Arx, clip ça »" : T("« Arx, clip that »", "\"Arx, clip that\"");
        return T($"Prêt · {key} ou {phrase} · le micro écoute", $"Ready · {key} or {phrase} · microphone listening");
    }
    public string VoiceProblem => T("Commande vocale indisponible : vérifie ton micro. Les touches marchent toujours", "Voice commands unavailable: check your microphone. Keys still work");
    public string MarkAdded => T("Repère posé", "Mark added");
    public string MarkFailed => T("Repère non enregistré", "Mark not saved");
    public string DeleteQuestion => T("Supprimer le dernier clip ? Dis « Arx, oui » ou « Arx, non »", "Delete the last clip? Say \"Arx, yes\" or \"Arx, no\"");
    public string DeleteCancelled => T("Clip gardé", "Clip kept");
    public string Deleted => T("Clip mis à la corbeille", "Clip moved to the recycle bin");
    public string DeleteFailed => T("Suppression impossible", "Could not delete");
    public string NothingToDelete => T("Aucun clip récent à supprimer", "No recent clip to delete");
    public string SoftwareEncoder => T("Encodage par le processeur : aucun encodeur de carte graphique utilisable", "Encoding on the processor: no usable graphics card encoder");
    public string CodecFallback(string codec) => T($"{codec} indisponible sur cette carte, H.264 utilisé", $"{codec} unavailable on this card, using H.264");
    public string CaptureProblem => T("La capture s'est arrêtée, nouvel essai en cours", "Capture stopped, retrying");
    public string BufferFallback => T("Disque du tampon indisponible : 60 dernières secondes gardées en mémoire", "Buffer disk unavailable: keeping the last 60 seconds in memory");
    public string PressNewKey => T("Appuie sur la nouvelle touche · Échap pour annuler", "Press the new key · Esc to cancel");
    public string KeyChanged(string key) => T($"Nouvelle touche : {key}", $"New key: {key}");
    public string KeyUnchanged => T("Touche inchangée", "Key unchanged");
    public string KeyConflict => T("Cette touche sert déjà à une autre action", "That key is already used for another action");
    public string Welcome(string key) => T($"ARX REWIND est prêt. Lance un jeu, puis {key}", $"ARX REWIND is ready. Start a game, then {key}");
    public string StartFailedTitle => "ARX REWIND";
    public string StartFailed(string detail) => T($"ARX REWIND n'a pas pu démarrer.\n\n{detail}\n\nRéinstalle l'application. Si le problème revient, envoie les journaux.",
        $"ARX REWIND could not start.\n\n{detail}\n\nReinstall the app. If it happens again, send the logs.");
    public string LogsExported => T("Journaux exportés sur le bureau", "Logs exported to the desktop");
    public string LogsExportFailed => T("Export des journaux impossible", "Could not export logs");
    public string UpdateReady(string version) => T($"Version {version} prête à installer", $"Version {version} ready to install");
    public string UpdateNone => T("Tu as déjà la dernière version", "You already have the latest version");
    public string UpdateInstalled(string version) => T($"Mise à jour installée : version {version}", $"Updated to version {version}");
    public string UpdateNotInstalled => T("Mises à jour réservées à la version installée", "Updates need the installed version");
    public string UpdateFailed => T("Recherche de mise à jour impossible", "Could not check for updates");
    public string FolderUnavailable => T("Ce dossier n'est pas accessible en écriture", "That folder is not writable");
}
