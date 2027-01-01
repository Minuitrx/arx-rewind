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

    // Réglages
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
