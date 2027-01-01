using Arx.Core.Config;
using Arx.Core.Replay;

namespace Arx.Studio;

/// <summary>Tous les textes de l'interface, en français et en anglais.</summary>
internal sealed class UiText(bool french)
{
    public bool IsFrench { get; } = french;
    private string T(string fr, string en) => IsFrench ? fr : en;

    public string Clips => T("Clips", "Clips");
    public string Settings => T("Réglages", "Settings");
    public string Search => T("Chercher un jeu, un titre, un tag", "Search a game, a title, a tag");
    public string All => T("Tous", "All");
    public string Favorites => T("Favoris", "Favorites");
    public string Summary(int count, string size) => T($"{count} {(count > 1 ? "fichiers" : "fichier")} · {size}", $"{count} {(count == 1 ? "file" : "files")} · {size}");
    public string EmptyTitle => T("Aucun clip pour l'instant", "No clips yet");
    public string EmptyText(string key) => T($"Lance un jeu, puis appuie sur {key} juste après un beau moment.", $"Start a game, then press {key} right after a great moment.");
    public string NoResult => T("Rien ne correspond à cette recherche.", "Nothing matches this search.");
    public string Today => T("Aujourd'hui", "Today");
    public string Yesterday => T("Hier", "Yesterday");
    public string Size(long bytes) => bytes < 1L << 20 ? T($"{(bytes + 1023) / 1024} Ko", $"{(bytes + 1023) / 1024} KB") : bytes >= 1L << 30 ? T($"{bytes / 1073741824.0:0.0} Go", $"{bytes / 1073741824.0:0.0} GB") : T($"{bytes / 1048576.0:0} Mo", $"{bytes / 1048576.0:0} MB");

    private static readonly string[] MonthsFr = ["janvier", "février", "mars", "avril", "mai", "juin", "juillet", "août", "septembre", "octobre", "novembre", "décembre"];
    private static readonly string[] MonthsEn = ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];
    public string Day(DateTime date, DateTime today) =>
        date.Date == today.Date ? Today : date.Date == today.Date.AddDays(-1) ? Yesterday :
        T($"{date.Day} {MonthsFr[date.Month - 1]}", $"{MonthsEn[date.Month - 1]} {date.Day}") + (date.Year == today.Year ? "" : $" {date.Year}");

    public string Edit => T("Ouvrir et modifier", "Open and edit");
    public string CopyFile => T("Copier le fichier", "Copy file");
    public string CopyForDiscord(int megabytes) => T($"Copier en moins de {megabytes} Mo", $"Copy under {megabytes} MB");
    public string AddFavorite => T("Ajouter aux favoris", "Add to favorites");
    public string RemoveFavorite => T("Retirer des favoris", "Remove from favorites");
    public string TitleAndTags => T("Titre et tags", "Title and tags");
    public string ShowInFolder => T("Afficher dans le dossier", "Show in folder");
    public string Delete => T("Supprimer", "Delete");
    public string DeleteQuestion(string name) => T($"Mettre « {name} » à la corbeille ?", $"Move “{name}” to the recycle bin?");
    public string Cancel => T("Annuler", "Cancel");
    public string Save => T("Enregistrer", "Save");
    public string Title => T("Titre", "Title");
    public string Tags => T("Tags, séparés par des virgules", "Tags, separated by commas");
    public string Copied => T("Copié. Colle-le dans Discord avec Ctrl+V.", "Copied. Paste it in Discord with Ctrl+V.");
    public string Compressing(int percent) => T($"Compression… {percent} %", $"Compressing… {percent}%");
    public string Exporting(int percent) => T($"Export… {percent} %", $"Exporting… {percent}%");
    public string Exported(string size) => T($"Exporté · {size}", $"Exported · {size}");
    public string ExportedCopy(string size) => T($"Exporté sans perte · {size}", $"Exported losslessly · {size}");
    public string Failed(string reason) => T($"Impossible : {reason}", $"Failed: {reason}");
    public string Unreadable => T("Fichier illisible", "Unreadable file");

    // Éditeur
    public string Back => T("Retour", "Back");
    public string Export => T("Exporter", "Export");
    public string Lossless => T("Sans ré-encodage : aucune perte", "No re-encoding: lossless");
    public string Reencoded => T("Ré-encodé par la carte graphique", "Re-encoded by the graphics card");
    public string Play => T("Lecture", "Play");
    public string Pause => T("Pause", "Pause");
    public string MarkIn => T("Début ici", "Start here");
    public string MarkOut => T("Fin ici", "End here");
    public string Split => T("Couper ici", "Split here");
    public string Speed => T("Vitesse", "Speed");
    public string Volume => T("Volume", "Volume");
    public string NoSound => T("Ce clip est muet.", "This clip has no sound.");
    public string Role(AudioRole role) => role switch
    {
        AudioRole.Game => T("Jeu", "Game"),
        AudioRole.Microphone => T("Micro", "Microphone"),
        AudioRole.Chat => "Discord",
        _ => T("Tout", "Everything"),
    };
    public string Framing => T("Cadrage", "Framing");
    public string ShapeOriginal => T("Original", "Original");
    public string Fill => T("Remplir", "Fill");
    public string Blur => T("Fond flou", "Blurred");
    public string Position => T("Position du cadre", "Frame position");
    public string TextLabel => T("Texte", "Text");
    public string TextHint => T("Écris ici", "Type here");
    public string AddText => T("Ajouter un texte", "Add text");
    public string TextWhen => T("Affiché pendant tout le montage, en bas", "Shown for the whole edit, at the bottom");
    public string Parts => T("Morceaux", "Parts");
    public string AddClip => T("Ajouter un clip", "Add a clip");
    public string RemovePart => T("Retirer", "Remove");
    public string MoveLeft => T("Avancer", "Move earlier");
    public string ChooseClip => T("Choisir un clip à ajouter", "Choose a clip to add");

    // Bouclier de partage
    public string Shield => T("Infos privées", "Private info");
    public string FindSecrets => T("Chercher dans l'image", "Search the picture");
    public string DrawZone => T("Tracer une zone", "Draw an area");
    public string DrawHint => T("Trace un rectangle sur l'image, à la souris.", "Draw a rectangle on the picture with the mouse.");
    public string DrawNeedsOriginal => T("Choisis d'abord le cadrage Original, puis trace la zone.", "Pick the Original framing first, then draw the area.");
    public string ShieldNote => T("Trouve les e-mails, les adresses IP, les notifications Discord de Windows et tes pseudos (Réglages › Partage). Il peut en manquer : regarde le clip avant de l'envoyer.", "Finds emails, IP addresses, Discord notifications from Windows and your names (Settings › Sharing). It can miss some: watch the clip before you send it.");
    public string SecretName(Core.Shield.SecretKind kind) => kind switch
    {
        Core.Shield.SecretKind.Email => "E-mail",
        Core.Shield.SecretKind.IpAddress => T("Adresse IP", "IP address"),
        Core.Shield.SecretKind.Name => T("Pseudo", "Name"),
        Core.Shield.SecretKind.Notification => "Notification",
        _ => T("Zone tracée", "Drawn area"),
    };
    public string WholeClip => T("Pendant tout le clip", "For the whole clip");
    public string BlurZone => T("Flouter", "Blur");
    public string LeaveZone => T("Laisser", "Leave");
    public string BlurAll => T("Tout flouter", "Blur all");
    public string LeaveAll => T("Tout laisser", "Leave all");
    public string Scanning(int percent) => T($"Lecture de l'image… {percent} %", $"Reading the picture… {percent}%");
    public string SecretsFound(int count) => count == 0 ? T("Rien trouvé. Regarde quand même le clip avant de l'envoyer.", "Nothing found. Still watch the clip before you send it.") : count == 1 ? T("Une zone à vérifier", "One area to check") : T($"{count} zones à vérifier", $"{count} areas to check");
    public string OpenZones(int count) => count == 1 ? T("Une zone trouvée attend ta réponse. Faut-il la flouter ?", "One area still needs your answer. Blur it?") : T($"{count} zones trouvées attendent ta réponse. Faut-il les flouter ?", $"{count} areas still need your answer. Blur them?");
    public string GameFirst => T("Un jeu tourne. Cette analyse attend la fin de ta partie, pour ne pas le ralentir.", "A game is running. This search waits until you are done, so it does not slow it down.");
    public string NoTextReader => T("Windows n'a aucune reconnaissance de texte installée. Ajoute une langue dans Paramètres › Heure et langue.", "Windows has no text recognition installed. Add a language in Settings › Time & language.");
    public string PrivateNames => T("Pseudos à repérer", "Names to look for");
    public string PrivateNamesHint => T("Le tien, ceux de tes amis, ton vrai nom. Séparés par des virgules. Cette liste reste sur ton PC.", "Yours, your friends', your real name. Separated by commas. This list stays on your PC.");

    // Recherche par la parole et sous-titres
    public string SearchSpoken => T("Chercher un jeu, un titre, une phrase dite", "Search a game, a title, something said");
    public string Quote(string words) => T($"« {words} »", $"“{words}”");
    public string SecSpeech => T("Paroles", "Speech");
    public string SpeechWhat => T("Tape ce que tu as dit, par exemple « quel clutch », et retrouve le moment exact. Sert aussi aux sous-titres.", "Type what you said, such as “what a clutch”, and jump to the exact moment. Also used for subtitles.");
    public string SpeechAbsent(string size) => T($"Pas encore installé. À télécharger une seule fois : {size}.", $"Not installed yet. Downloaded once: {size}.");
    public string SpeechInstall => T("Télécharger", "Download");
    public string SpeechStep(Core.Speech.SpeechModelStep step, int percent) => step switch
    {
        Core.Speech.SpeechModelStep.Download => T($"Téléchargement… {percent} %", $"Downloading… {percent}%"),
        Core.Speech.SpeechModelStep.Check => T("Vérification…", "Checking…"),
        _ => T($"Installation… {percent} %", $"Installing… {percent}%"),
    };
    public string SpeechReady => T("Prêt. Tes clips sont écoutés quand cette fenêtre est ouverte.", "Ready. Your clips are processed while this window is open.");
    public string SpeechWaiting(int count) => T($"{count} en attente de la fin de ta partie", $"{count} waiting for your game to end");
    public string SpeechRemove => T("Supprimer", "Remove");
    public string SpeechRemoveQuestion => T("Supprimer le modèle et toutes les transcriptions ? Tes clips restent.", "Remove the model and every transcript? Your clips stay.");
    public string SpeechCost => T("Tout se passe sur ton PC : aucun son n'est envoyé. Il faut environ 1 Go de RAM pendant l'analyse, jamais pendant une partie, et 660 Mo sur le disque.", "Everything stays on your PC: no sound is sent. It needs about 1 GB of RAM while working, never during a game, and 660 MB of disk space.");
    public string NoConnection => T("connexion impossible. Le téléchargement reprendra où il s'est arrêté.", "no connection. The download will resume where it stopped.");
    public string ListeningTo(int count) => count == 1 ? T("1 clip en cours d'écoute", "processing 1 clip") : T($"{count} clips à écouter", $"{count} clips to process");
    public string Listening => T("Écoute en cours…", "Processing…");
    public string Subtitles => T("Sous-titres", "Subtitles");
    public string SubtitlesNone => T("Aucun", "None");
    public string SubtitlesShow => T("Afficher", "Show");
    public string SubtitlesAll => T("Tous", "Everyone");
    public string Speaker(AudioRole role) => role switch { AudioRole.Microphone => T("Toi", "You"), AudioRole.Chat => "Discord", _ => T("Son du clip", "Clip sound") };
    public string FixWords => T("Corriger le texte", "Fix the text");
    public string NothingSaid => T("Personne ne parle dans ce clip.", "Nobody speaks in this clip.");
    public string SubtitlesNeedModel => T("Il faut d'abord installer la reconnaissance des paroles.", "Speech recognition has to be installed first.");
    public string OpenSpeechSettings => T("Voir dans les réglages", "Open settings");
    public string TranscribeNow => T("Écouter ce clip", "Process this clip");

    // Multi-POV
    public string Pov => T("Points de vue", "Points of view");
    public string PovWhat => T("Un ami était là ? Ajoute son clip : les deux vues se calent toutes seules, au son.", "Was a friend there? Add their clip: both views line up by themselves, using the sound.");
    public string AddFriend => T("Ajouter la vue d'un ami", "Add a friend's view");
    public string SendMyView => T("Envoyer ma vue à un ami", "Send my view to a friend");
    public string SendHint(int megabytes) => T($"Ce morceau, en moins de {megabytes} Mo, à coller dans Discord", $"This part, under {megabytes} MB, to paste in Discord");
    public string You => T("Toi", "You");
    public string Friend(int number) => number == 1 ? T("Ami", "Friend") : T($"Ami {number}", $"Friend {number}");
    public string SplitScreen => T("Partagé", "Split");
    public string Inset => T("Incrusté", "Inset");
    public string BigView => T("En grand", "Full size");
    public string NotFilmedHere => T("Ton ami ne filmait pas à ce moment.", "Your friend was not recording at that time.");
    public string ViewEverywhere => T("Cette vue partout", "Use this view everywhere");
    public string AutoCamera => T("Alterner les caméras", "Switch cameras");
    public string AutoCameraHint => T("Montre la personne qui parle ou à qui il arrive quelque chose", "Shows whoever is talking or in the action");
    public string ChoosingCameras => T("Choix des caméras…", "Choosing cameras…");
    public string CamerasChosen(int shots) => shots < 2 ? T("Une seule caméra suffit ici.", "One camera is enough here.") : T($"{shots} plans. Clique sur l'un d'eux pour le changer.", $"{shots} shots. Click one to change it.");
    public string Syncing => T("Calage des deux vues…", "Lining up both views…");
    public string SyncDone => T("Vues calées au son.", "Views lined up by sound.");
    public string SyncToCheck => T("Calage approximatif. Vérifie, puis ajuste avec Plus tôt et Plus tard.", "Rough match. Check it, then adjust with Earlier and Later.");
    public string SyncFailed => T("Aucun son en commun. Cale les vues à la main.", "No sound in common. Line up the views by hand.");
    public string SyncedBySound => T("Calé au son", "Lined up by sound");
    public string SyncedRoughly => T("Calé à peu près, à vérifier", "Roughly lined up, please check");
    public string SyncedByClock => T("Calé sur l'heure des PC, à vérifier", "Lined up by PC clocks, please check");
    public string SyncedByHand => T("Calé à la main", "Lined up by hand");
    public string NotSynced => T("Non calé", "Not lined up");
    public string Earlier => T("Plus tôt", "Earlier");
    public string Later => T("Plus tard", "Later");
    public string EarlierHint(string name) => T($"L'action arrive plus tôt chez {name}", $"The action comes earlier for {name}");
    public string LaterHint(string name) => T($"L'action arrive plus tard chez {name}", $"The action comes later for {name}");
    public string Remove => T("Retirer", "Remove");
    public string AlreadyThere => T("Cette vue est déjà là, ou il y en a déjà quatre.", "This view is already there, or you already have four.");
    public string MyView => T("ma vue", "my view");
    public string ViewOf(string name) => T($"vue de {name}", $"{name}'s view");
    public string PlayerName => T("Ton pseudo", "Your name");
    public string PlayerNameHint => T("Écrit dans les clips que tu envoies à tes amis depuis Points de vue.", "Written in the clips you send to friends from Points of view.");

    // Fluidité
    public string Smoothness => T("Fluidité", "Smoothness");
    public string FrameTimes => T("Temps de chaque image", "Frame times");
    public string AverageFps => T("Moyenne", "Average");
    public string LowFps => T("1 % bas", "1% low");
    public string LowFpsHint => T("99 images sur 100 vont au moins à cette vitesse.", "99 frames out of 100 are at least this fast.");
    public string WorstFrame => T("Pire image", "Worst frame");
    public string Milliseconds(double ms) => ms < 100 ? FormattableString.Invariant($"{ms:0.0} ms").Replace(".", IsFrench ? "," : ".") : $"{ms:0} ms";
    public string NoFreeze => T("Aucun freeze dans ce clip.", "No freeze in this clip.");
    public string FreezeCount(int count) => count == 1 ? "1 freeze" : $"{count} freezes";
    public string GoToFreeze => T("Aller juste avant ce freeze", "Jump to just before this freeze");
    public string MeasureFrames => T("Mesurer les FPS en jeu", "Measure FPS in game");
    public string MeasureFramesHint => T("Garde le temps de chaque image avec tes clips, pour voir les freezes dans l'éditeur. Rien n'entre dans le jeu.", "Keeps every frame time with your clips, to see freezes in the editor. Nothing enters the game.");
    public string FramesNeedRights => T("Windows réserve cette mesure à un groupe d'utilisateurs. Un clic t'y ajoute, Windows te demande de confirmer. ARX REWIND, lui, ne tourne jamais en administrateur.", "Windows keeps this measure for a group of users. One click adds you to it, and Windows asks you to confirm. ARX REWIND itself never runs as administrator.");
    public string FramesAllow => T("Autoriser", "Allow");
    public string FramesLogOff => T("C'est autorisé. Ferme ta session Windows puis rouvre-la : la mesure marchera ensuite.", "Allowed. Sign out of Windows and back in: measuring will work after that.");
    public string FramesReady => T("Autorisé par Windows.", "Allowed by Windows.");
    public string FramesForbid => T("Retirer l'autorisation", "Remove permission");
    public string FramesRefused => T("Windows n'a pas donné l'autorisation.", "Windows did not give permission.");

    // Musique et best-of
    public string Music => T("Musique", "Music");
    public string AddMusic => T("Ajouter une musique", "Add music");
    public string ChooseMusic => T("Choisir une musique", "Choose music");
    public string NoMusic => T("Sans musique", "No music");
    public string MusicStart => T("Début", "Start");
    public string MusicUnreadable => T("Cette musique n'a pas pu être lue.", "This music could not be read.");
    public string MusicNote => T("Un fichier de ton PC. Les coupes tombent sur ses temps. Une musique protégée peut faire retirer la vidéo en ligne.", "A file from your PC. Cuts land on its beats. Copyrighted music can get the video taken down online.");
    public string SnapCuts => T("Caler les coupes sur le rythme", "Snap cuts to the beat");
    public string SnapCutsHint => T("Déplace la fin de chaque morceau sur le temps le plus proche", "Moves the end of each part to the nearest beat");
    public string NoRhythm => T("Rythme introuvable dans cette musique. Les plans ont une durée fixe.", "No beat found in this music. Shots have a fixed length.");
    public string BestOf => "Best-of";
    public string BestOfHint => T("Un montage de ta dernière session", "A montage of your last session");
    public string SessionReady(int clips) => T($"{clips} clips pendant ta dernière session. On en fait un best-of ?", $"{clips} clips in your last session. Make a best-of?");
    public string SeeBestOf => T("Préparer", "Prepare");
    public string NotNow => T("Non merci", "No thanks");
    public string SessionDetail(int clips, string day, DateTime from, DateTime to) => T($"{day}, de {from:HH:mm} à {to:HH:mm} : {clips} {(clips == 1 ? "clip" : "clips")}. Les moments forts sont choisis au son et avec tes repères.", $"{day}, {from:HH:mm} to {to:HH:mm}: {clips} {(clips == 1 ? "clip" : "clips")}. Highlights are picked from the sound and your markers.");
    public string Length => T("Durée", "Length");
    public string CreateBestOf => T("Créer", "Create");
    public string MakingBestOf(int percent) => T($"Écoute des clips… {percent} %", $"Listening to clips… {percent}%");
    public string NothingForBestOf => T("Ces clips sont trop courts pour un best-of.", "These clips are too short for a best-of.");
    public string BestOfReady(int shots) => shots == 1 ? T("1 plan. Tout reste modifiable.", "1 shot. Everything can be changed.") : T($"{shots} plans. Tout reste modifiable.", $"{shots} shots. Everything can be changed.");

    // Accueil
    public string Continue => T("Continuer", "Continue");
    public string WelcomeDone => T("C'est parti", "Let's go");
    public string WelcomeTitle => T("Tu joues. ARX garde.", "You play. ARX keeps.");
    public Func<string, bool, string> WelcomeText => (key, _) => T($"Les derniers instants de ton jeu sont toujours en réserve. Un beau moment ? Appuie sur {key} juste après : il devient un clip.", $"The last moments of your game are always on hand. Something great happened? Press {key} right after, and it becomes a clip.");
    public string WelcomeSoundTitle => T("Le jeu, toi et tes amis", "The game, you and your friends");
    public Func<string, bool, string> WelcomeSoundText => (_, _) => T("Chacun a sa piste. Tu pourras couper ta voix ou celle de Discord après coup.", "Each one gets its own track. You can mute your voice or Discord afterwards.");
    public string WelcomeVoiceTitle => T("Ou dis-le, simplement", "Or just say it");
    public Func<string, bool, string> WelcomeVoiceText => (_, voice) => voice
        ? T("« Arx, clip ça », sans lâcher ta souris. C'est facultatif, et ça se change à tout moment dans les réglages.", "« Arx, clip ça », without letting go of your mouse. It is optional, and you can change it any time in the settings.")
        : T("« Arx, clip that », sans lâcher ta souris. C'est facultatif, et ça se change à tout moment dans les réglages.", "\"Arx, clip that\", without letting go of your mouse. It is optional, and you can change it any time in the settings.");

    // Réglages
    public string BufferHint => T("Disque : peu de RAM utilisée. Mémoire : aucune écriture sur le disque.", "Disk: uses little RAM. Memory: writes nothing to the disk.");
    public string Encoder => T("Encodeur", "Encoder");
    public string EncoderHint => T("Automatique choisit ta carte graphique. À changer seulement en cas de problème.", "Automatic picks your graphics card. Change it only if something goes wrong.");
    public string EncoderName(EncoderChoice e) => e switch { EncoderChoice.Auto => Automatic, EncoderChoice.Amf => "AMD", EncoderChoice.Nvenc => "NVIDIA", EncoderChoice.Qsv => "Intel", _ => T("Processeur", "Processor") };
    public string Source => T("Image capturée", "What is captured");
    public string SourceHint => T("Automatique filme la fenêtre du jeu, et l'écran si le jeu ne se laisse pas filmer.", "Automatic records the game window, or the screen if the game cannot be recorded.");
    public string GameWindow => T("Fenêtre du jeu", "Game window");
    public string WholeScreen => T("Écran entier", "Entire screen");
    public string Cursor => T("Montrer la souris", "Show the mouse");
    public string SecGames => T("Jeux", "Games");
    public string MissingGame => T("Un jeu n'est pas reconnu ?", "A game is not recognized?");
    public string MissingGameHint => T("Choisis son fichier .exe. Les jeux Steam, Epic et la plupart des autres sont trouvés seuls.", "Choose its .exe file. Steam, Epic and most other games are found on their own.");
    public string ChooseProgram => T("Choisir le programme", "Choose program");
    public string Programs => T("Programmes", "Programs");
    public string AddedGame(string exe) => T($"{exe} · ajouté par toi", $"{exe} · added by you");
    public string IgnoredGame(string exe) => T($"{exe} · jamais capturé", $"{exe} · never captured");
    public string NoGameChoice => T("Aucun jeu ajouté ou exclu.", "No game added or excluded.");
    public string DesktopToo => T("Capturer aussi le bureau", "Also capture the desktop");
    public string DesktopHint => T("Hors des jeux, tout ton écran est gardé en réserve, messages compris.", "Outside games, your whole screen is kept on hand, messages included.");
    public string SecHelp => T("Aide", "Help");
    public string ExportLogs => T("Un problème ?", "Something wrong?");
    public string ExportLogsHint => T("Crée un fichier zip sur ton bureau, à envoyer. Ton nom n'y figure pas.", "Creates a zip file on your desktop for you to send. Your name is not in it.");
    public string ExportLogsAction => T("Exporter les journaux", "Export logs");
    public string Measure => T("RAM et processeur", "RAM and processor");
    public string MeasureHint => T("Lance la mesure, puis retourne dans ton jeu pendant une minute.", "Start measuring, then go back to your game for a minute.");
    public string MeasureAction => T("Mesurer", "Measure");
    public string Guide => T("Revoir l'accueil", "See the introduction again");
    public string GuideAction => T("Ouvrir", "Open");
    public string AgentAbsent => T("ARX REWIND ne tourne pas près de l'horloge. Relance-le depuis le menu Démarrer.", "ARX REWIND is not running near the clock. Start it again from the Start menu.");
    public string Version(string version) => $"ARX REWIND {version}";
    public string VoiceTalkNote(string key) => T($"La voix écoute aussi quand {key} n'est pas enfoncée. Le clip, lui, respecte toujours cette touche.", $"Voice also listens while {key} is not held. Your clips still respect that key.");
    public string SecClips => T("Clips", "Clips");
    public string SecVideo => T("Vidéo", "Video");
    public string SecSound => T("Son", "Sound");
    public string SecVoice => T("Voix", "Voice");
    public string Voice => T("Commande vocale", "Voice commands");
    public string VoiceHint => T("Ton micro est écouté pendant les parties seulement, sur ton PC. Rien ne part sur internet, et seules les commandes comprises sont notées dans le journal.", "Your microphone is listened to only while you play, on your PC. Nothing goes online, and only recognized commands are written to the log.");
    public string VoiceLanguage => T("Langue écoutée", "Spoken language");
    public string VoicePhrases => T("Tes phrases pour garder un clip", "Your own phrases to save a clip");
    public string VoicePhrasesHint => T("À dire après « Arx ». Sépare-les par des virgules.", "Said after \"Arx\". Separate them with commas.");
    public string VoicePhrasesExample => T("garde ça, belle action", "save this, nice play");
    public string VoiceUnknown(string words) => T($"Mot inconnu du moteur vocal : {words}. Essaie un autre mot.", $"Unknown to the voice engine: {words}. Try another word.");
    public string VoiceSay => T("Ce que tu peux dire", "What you can say");
    public (string Phrase, string Effect)[] VoiceCommands(bool french) => french
        ? [("Arx, clip ça", T("garde le dernier moment", "saves the last moment")),
           ("Arx, clip les deux dernières minutes", T("jusqu'à cinq minutes, ou ta durée si elle est plus longue", "up to five minutes, or your own length if longer")),
           ("Arx, marque", T("pose un repère, visible dans l'éditeur", "adds a mark, shown in the editor")),
           ("Arx, supprime le dernier", T("met le dernier clip à la corbeille, après « Arx, oui »", "moves the last clip to the recycle bin, after « Arx, oui »"))]
        : [("Arx, clip that", T("garde le dernier moment", "saves the last moment")),
           ("Arx, clip the last two minutes", T("jusqu'à cinq minutes, ou ta durée si elle est plus longue", "up to five minutes, or your own length if longer")),
           ("Arx, mark", T("pose un repère, visible dans l'éditeur", "adds a mark, shown in the editor")),
           ("Arx, delete the last one", T("met le dernier clip à la corbeille, après « Arx, yes »", "moves the last clip to the recycle bin, after \"Arx, yes\""))];
    public string VoiceMemoryNote => T("Avec le tampon en mémoire, la voix ne peut pas remonter plus loin que la durée de la touche clip.", "With the buffer in memory, voice cannot go back further than the clip key length.");
    public string SecStorage => T("Espace disque", "Storage");
    public string SecShare => T("Partage", "Sharing");
    public string SecGeneral => T("Général", "General");
    public string ClipLength => T("Durée gardée par la touche clip", "Length saved by the clip key");
    public string ClipKey => T("Touche clip", "Clip key");
    public string RecordKey => T("Démarrer ou arrêter un enregistrement", "Start or stop recording");
    public string ScreenshotKey => T("Capture d'écran", "Screenshot");
    public string PressKey => T("Appuie sur une touche…", "Press a key…");
    public string KeyUsed => T("Cette touche est déjà prise", "This key is already used");
    public string BufferPlace => T("Tampon", "Buffer");
    public string OnDisk => T("Disque", "Disk");
    public string InMemory => T("Mémoire", "Memory");
    public string Quality => T("Qualité", "Quality");
    public string QualityName(VideoQuality q) => q switch { VideoQuality.Light => T("Légère", "Light"), VideoQuality.Standard => "Standard", VideoQuality.High => T("Élevée", "High"), _ => T("Maximale", "Maximum") };
    public string Resolution => T("Résolution maximale", "Maximum resolution");
    public string GameSize => T("Taille du jeu", "Game size");
    public string Rate => T("Images par seconde", "Frames per second");
    public string Format => T("Format", "Format");
    public string FormatHint => T("H.264 est lu partout. HEVC et AV1 pèsent moins lourd, mais Discord ne les affiche pas toujours.", "H.264 plays everywhere. HEVC and AV1 are smaller, but Discord may not show them.");
    public string GameSound => T("Son du jeu", "Game sound");
    public string Microphone => T("Micro", "Microphone");
    public string DiscordTrack => T("Discord sur sa propre piste", "Discord on its own track");
    public string DiscordHint => T("La voix de tes amis est enregistrée. Préviens-les.", "Your friends' voices are recorded. Let them know.");
    public string Device => T("Périphérique", "Device");
    public string DefaultDevice => T("Micro par défaut de Windows", "Windows default microphone");
    public string Level => T("Niveau", "Level");
    public string Test => T("Tester le micro", "Test microphone");
    public string StopTest => T("Arrêter le test", "Stop test");
    public string Gain => T("Volume du micro", "Microphone volume");
    public string Noise => T("Réduction de bruit", "Noise reduction");
    public string NoiseHint => T("Efface un bruit constant : ventilateur, souffle. Pas le clavier.", "Removes constant noise: fans, hiss. Not the keyboard.");
    public string PushToTalk => T("Appuyer pour parler", "Push to talk");
    public string AlwaysOpen => T("Micro toujours ouvert", "Microphone always on");
    public string Folder => T("Dossier des clips", "Clips folder");
    public string Change => T("Changer", "Change");
    public string Limit => T("Place maximale", "Maximum size");
    public string NoLimit => T("Aucune limite", "No limit");
    public string LimitHint => T("Au-delà, les plus vieux clips sont supprimés pour de bon. Jamais les favoris, les montages ni les captures.", "Beyond it, the oldest clips are permanently deleted. Never favorites, edits or screenshots.");
    public string LimitQuestion(string size) => T($"Tu dépasses déjà cette limite de {size}. Les plus vieux clips non favoris seront supprimés maintenant, sans passer par la corbeille.", $"You are already {size} over this limit. The oldest clips that are not favorites will be permanently deleted now.");
    public string ShareSize => T("Taille visée", "Target size");
    public string ShareHint => T("10 Mo : limite de Discord sans abonnement.", "10 MB: Discord limit without a subscription.");
    public string Language => T("Langue", "Language");
    public string Automatic => T("Automatique", "Automatic");
    public string StartWithWindows => T("Démarrer avec Windows", "Start with Windows");
    public string AutoUpdate => T("Mises à jour automatiques", "Automatic updates");
    public string Sounds => T("Sons de confirmation", "Confirmation sounds");
    public string Overlay => T("Messages à l'écran", "On-screen messages");
    public string Megabytes(int n) => T($"{n} Mo", $"{n} MB");
    public string Gigabytes(int n) => T($"{n} Go", $"{n} GB");
    public string Duration(int s) => s < 60 ? $"{s} s" : s % 60 == 0 ? $"{s / 60} min" : $"{s / 60} min {s % 60}";
}
