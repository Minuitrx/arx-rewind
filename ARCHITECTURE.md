# Architecture

## Vue d'ensemble

```
┌──────────────────── ArxRewind.exe (agent, NativeAOT) ────────────────────┐
│                                                                          │
│  Fil « raccourcis »         Fil « capture »            Fil « écriture »  │
│  RegisterHotKey             horloge 60 Hz              vide l'anneau     │
│  + Raw Input                WGC → shader NV12          → segments        │
│        │                    → AMF / NVENC / QSV        → enregistrement  │
│        │                          │                          │           │
│        │                          └── anneau natif ──────────┘           │
│        ▼                                                     ▼           │
│  Fil « clips » ◄──────────── segments (disque ou RAM) ────────           │
│  attend l'instant de F8, assemble le MP4 sans ré-encoder                 │
└──────────────────────────────────────────────────────────────────────────┘
        ▲ fichier de réglages partagé, puis message « relis-le »
┌───────┴────────── ArxRewind.App.exe (interface) ─────────┐
│  Bibliothèque, éditeur, réglages. Fermée = 0 Mo utilisé. │
│  Pilote ffmpeg.exe, lancé pour chaque aperçu ou export.  │
└──────────────────────────────────────────────────────────┘
        ▲ messages « commande comprise », « micro à l'écoute »
┌───────┴────────── ArxVoix.exe (commande vocale) ─────────┐
│  Seulement si la voix est activée, et pendant un jeu.    │
│  Micro → Vosk, hors ligne → commande pour l'agent.       │
└──────────────────────────────────────────────────────────┘
```

Un cinquième fil de l'agent, « son », lit les sources WASAPI, fabrique les pistes et les encode en AAC.

## Arborescence

| Dossier | Rôle | Tourne sous Linux |
|---|---|---|
| `src/Arx.Core` | Logique pure : buffer, segments, raccourcis, détection de jeu, réglages, textes | oui |
| `src/Arx.Media` | FFmpeg : encodeurs, écriture MP4, PNG | oui |
| `src/Arx.Windows` | Direct3D 11, Windows.Graphics.Capture, Win32 | non |
| `src/Arx.Agent` | L'exécutable de la zone de notification | non |
| `src/Arx.Studio` | `ArxRewind.App.exe`, l'interface (Avalonia, NativeAOT) | oui, pour les tests d'écran |
| `src/Arx.Voice` | `ArxVoix.exe`, écoute du micro et reconnaissance des commandes | non, mais le moteur et la liste de phrases sont dans `Core` et testés sous Linux |
| `src/Arx.Measure` | `ArxMesure.exe`, mesure RAM / CPU / GPU de l'agent | non |
| `tests/*` | Tests unitaires, faux jeu et test de bout en bout | en partie |

Tout ce qui peut être testé sans Windows est dans `Core` et `Media`.

## Priorité 1 : aucune injection

L'agent n'ouvre **jamais** un jeu en lecture mémoire, n'y charge aucune DLL et n'installe aucun hook clavier.

| Besoin | Moyen utilisé | Ce qu'on évite |
|---|---|---|
| Image | `Windows.Graphics.Capture`, fourni par Windows | Hook de `Present` |
| Touches | `RegisterHotKey` et Raw Input | `SetWindowsHookEx` |
| Jeu au premier plan | `GetForegroundWindow`, lu une fois par seconde | `SetWinEventHook` et tout autre hook |
| Son du jeu, son de Discord | Process loopback de WASAPI : le service audio de Windows fournit la copie | Hook de l'API audio |
| Nom du jeu | Chemin de l'exe via `PROCESS_QUERY_LIMITED_INFORMATION` | `PROCESS_VM_READ`, liste des modules |
| Confirmation à l'écran | Fenêtre séparée, transparente aux clics | Dessin dans le jeu |

Aucun éditeur d'anti-cheat ne publie de liste blanche pour ce genre d'outil. Ce tableau réduit le risque au minimum connu, il ne constitue pas une garantie de leur part.

## Priorité 2 : impact minimal

- **NativeAOT** pour l'agent : pas de compilateur JIT ni de runtime complet en mémoire.
- **La capture est tirée, pas poussée.** L'agent lit une image par battement d'horloge. Un jeu à 240 FPS ne déclenche pas 240 copies par seconde.
- **L'image reste sur le GPU.** Le shader convertit en NV12 dans la carte graphique, l'encodeur lit directement cette texture. Seul le flux déjà compressé (2 à 5 Mo/s) passe par la RAM.
- **Écran figé** : la cadence tombe à 2 images/s jusqu'au prochain mouvement.
- **Mises à jour** cherchées dans un processus temporaire, jamais pendant une partie. Installées seules après 3 minutes sans jeu.
- **Interface sans framework** : icône, menu et messages utilisent directement Win32 et GDI+, déjà présents dans Windows.

## Priorité 3 : un F8 n'est jamais perdu

| Risque | Parade |
|---|---|
| Une autre app possède déjà F8 (Medal, par exemple) | Deux écoutes indépendantes. Si `RegisterHotKey` échoue, Raw Input prend le relais |
| F8 pressé en courant ou accroupi (Maj, Ctrl) | La touche de clip accepte n'importe quel modificateur |
| Le même appui vu deux fois | Dédoublonnage par source, pas par délai : deux vrais appuis rapides comptent |
| Appui pendant une sauvegarde | File d'attente. Les segments nécessaires sont verrouillés dès l'appui |
| Appuis à moins d'une seconde d'écart | Fusionnés en un clip prolongé jusqu'au dernier appui |
| Dernières images encore dans l'encodeur | La sauvegarde attend l'instant exact de l'appui |
| Jeu fermé juste après l'action | Le buffer reste disponible 2 minutes |
| Réglage de stockage changé juste après l'appui | L'ancien buffer reste en vie jusqu'à la fin de la sauvegarde |
| Pilote graphique réinitialisé | La capture redémarre seule, l'ancien buffer est conservé |
| L'agent plante pendant la sauvegarde | Demande journalisée sur disque, reprise au lancement suivant |
| Disque du buffer plein | Bascule en RAM, avec avertissement |
| Disque des clips plein | Nouvelles tentatives, puis reprise au prochain lancement |
| Aucun jeu capturé | Son et message distincts : jamais de silence |

## Le son

- **Quatre pistes** : le mélange, puis le jeu, le micro et Discord. Le mélange est en premier parce que Discord et la plupart des lecteurs ne lisent que la première piste.
- **Une seule horloge** : Windows date le son et l'image avec le même compteur. Chaque échantillon est rangé à sa place exacte. La dérive entre la carte son et le PC est rattrapée un échantillon à la fois.
- **Horodatage agité** : quand le PC est saturé, l'heure annoncée tremble de quelques dizaines de millisecondes. Un écart isolé est ignoré, un écart qui dure est une vraie coupure.
- **Pistes permanentes** : source absente, la piste est muette et l'agent réessaie toutes les 3 s. Lancer Discord en pleine partie ne coupe pas le clip.
- **Repli** : si Windows refuse le son du jeu seul, tout le son du PC est capté à la place, et le journal le dit.

## La voix

- **Un programme à part** : le modèle vocal pèse plus lourd que tout l'agent. Séparé, il ne coûte rien quand la voix est éteinte, et une panne du moteur ne touche ni la capture ni F8. L'agent le relance, et renonce avec un message après trois échecs.
- **Le clip s'arrête où la phrase commence.** Micro et image sont datés par la même horloge : l'ordre « Arx, clip ça » n'est donc pas dans le clip, et le temps de reconnaissance ne fait rien perdre.
- **Repères** : chaque « Arx, marque » est une heure UTC dans `reperes.json`. À la création d'un clip ou d'un enregistrement, ceux qui tombent dedans lui sont rattachés.
- **Un seul processus écrit chaque fichier** : l'agent pour les repères, l'interface pour la bibliothèque.
- Choix du moteur et mesures : [docs/VOIX.md](docs/VOIX.md).

## L'éditeur

- **L'aperçu montre l'export** : les deux utilisent le même graphe de filtres FFmpeg, l'aperçu en plus petit.
- **Une simple coupe est recopiée sans ré-encodage.** Le début tombe entre deux images clés : une *edit list* MP4 cache les images en trop. La plupart des lecteurs la respectent. Un lecteur qui l'ignorerait montrerait au plus 2 s de plus.
- **Taille cible** : le débit est calculé depuis la durée, la résolution baisse si besoin, puis le résultat est mesuré et refait s'il dépasse.
- **Filtres LGPL uniquement** : `eq` et d'autres filtres GPL sont absents du build choisi. Le texte est dessiné par l'interface puis superposé : même police et même rendu dans l'aperçu et l'export.
- **Purge** : jamais un favori, un montage, une capture, un clip de moins d'une heure, ni un fichier qu'ARX REWIND n'a pas créé. Si la liste des favoris est illisible, rien n'est supprimé.

## La recherche par la parole

- **`ArxTexte.exe`, un programme à part** : le modèle occupe près de 1 Go de RAM. L'interface lui envoie un chemin par ligne et reçoit les mots datés. Elle le ferme quand il n'y a plus rien à lire, ou dès qu'un jeu démarre.
- **Une transcription par clip**, dans `paroles`. Supprimer le clip supprime ses paroles.
- **Sous-titres** : un script ASS, dessiné par libass dans le même graphe FFmpeg que le reste. L'aperçu et l'export sont donc identiques.
- Choix du moteur, mesures et limites : [docs/PAROLES.md](docs/PAROLES.md).

## Le Multi-POV

- **Un morceau de montage peut avoir plusieurs caméras** : le clip, et jusqu'à trois fichiers d'amis avec leur décalage. Coupes, ralenti, sous-titres, bouclier et export n'ont pas de cas particulier.
- **Calage** : heure du clip, puis corrélation de sons. Méthode, mesures et limites : [docs/MULTI-POV.md](docs/MULTI-POV.md).
- **Son** : toujours celui du clip principal.
- Les fichiers reçus sont lus par FFmpeg, jamais exécutés. Le pseudo qu'ils contiennent est raccourci et seulement affiché.

## La mesure des images

- **PresentMon**, l'outil ouvert d'Intel (MIT), tourne à côté du jeu pendant la partie. Il écoute les événements que Windows publie à chaque image (ETW). Aucun code n'entre dans le jeu.
- **Droits** : Windows réserve ces événements aux administrateurs et au groupe « Utilisateurs du journal de performances ». L'application reste sans droits. Elle demande une fois à ajouter la personne au groupe, et sait l'en retirer. Le droit compte à la prochaine ouverture de session.
- **Suivi léger d'abord** : seuls les événements de Direct3D sont écoutés. Si un jeu reste muet 20 secondes, sans doute en Vulkan ou OpenGL, l'agent passe au suivi complet. Ce second mode demande une vraie carte graphique : il n'a pas pu être essayé en CI.
- **Mémoire** : les images s'écrivent sur le disque au fil de l'eau, 16 octets chacune. L'agent n'accumule rien.
- **Calage** : chaque image porte l'heure de l'horloge du PC, la même que celle des clips.
- **Freeze** : une image d'au moins 50 ms, et trois fois plus longue que d'habitude. Un jeu bloqué à 30 images par seconde n'en compte donc pas à chaque image.
- **Arrêt** : la session de traçage appartient à Windows et survivrait à un programme tué. L'agent la ferme lui-même.
- **Graphe** : chaque colonne montre la pire image de sa tranche. Une moyenne cacherait les freezes.

## Le best-of automatique

- **Le son seulement** : chaque piste est lue au fil de l'eau, sans être gardée en mémoire. Un volume tous les quarts de seconde suffit.
- **Le résultat est un montage ordinaire** : morceaux, plus une musique. Il n'y a pas de format à part.
- **Rythme** : calculé ici, sans bibliothèque. Méthode et limites : [docs/BEST-OF.md](docs/BEST-OF.md).

## Le bouclier de partage

- **Lecture du texte** : `Windows.Media.Ocr`, intégré à Windows. Hors ligne, rien à télécharger, rien à ajouter à l'installateur. Il lui faut au moins une langue installée avec sa reconnaissance de texte.
- **Deux images par seconde**, agrandies à 1600 pixels de large au minimum. Une zone commence une demi-seconde avant la première lecture et finit une demi-seconde après la dernière. Une lecture ratée pendant moins de 5 s ne la coupe pas.
- **Erreurs de lecture prévues** : « © » pour « @ », virgule pour point, « 1 » pour « i ». Mieux vaut proposer une zone de trop qu'en rater une.
- **Cacher** : la zone est réduite à quelques points puis ré-étirée. C'est plus destructeur qu'un flou, qui peut parfois être défait.
- **Rien n'est décidé à ta place** : l'export s'arrête tant qu'une zone trouvée n'a pas de réponse.
- **Jamais pendant une partie** : l'interface demande à l'agent si un jeu tourne avant de commencer.

## Mesures réelles

Relevées par `ArxMesure.exe` pendant le scénario de la CI : application installée, jeu de test en 960×540, 60 images/s, quatre pistes de son, buffer de 15 s sur disque, 30 s de mesure.

| Valeur | Résultat |
|---|---|
| RAM privée de l'agent (colonne « Mémoire » du Gestionnaire des tâches) | **77,0 Mo** en moyenne, 80,9 Mo au maximum. 68,5 Mo avant l'ajout du son |
| Mémoire engagée de l'agent | 126,7 Mo |
| Interface ouverte | 82 Mo, fenêtre affichée en 0,2 s. Fermée : rien |
| Écart entre l'appui sur F8 et la dernière image du clip | 14 à 72 ms |
| CPU | non représentatif : cette machine n'a pas de carte graphique, tout y est calculé par le processeur |

Budget de 150 Mo : **tenu en CI, pas encore confirmé sur un PC de jeu.** Le pilote AMD, NVIDIA ou Intel charge sa propre mémoire dans l'agent, et une image en 1440p pèse plus lourd. Le test 7 de [TESTS_PC.md](TESTS_PC.md) donnera la vraie réponse.

## Vie privée

- En capture d'écran entier, l'image se fige dès que le jeu n'est plus au premier plan : le bureau et les messages n'entrent pas dans le clip.
- Les messages d'ARX REWIND sont exclus de la capture (`WDA_EXCLUDEFROMCAPTURE`).
- Le micro et Discord sont enregistrés dans le tampon et les clips, sur ce PC seulement. Chaque piste se désactive.
- L'export des journaux remplace le nom de l'utilisateur, celui du PC et le dossier personnel.
- La commande vocale est éteinte au départ. Le son qu'elle écoute n'est ni écrit ni envoyé, et le journal ne note que les commandes comprises.
- Aucune télémétrie. Seule connexion sortante : les mises à jour, sur GitHub.

## Format des segments

Chaque segment dure environ 4 s et commence par une image clé.

```
"ARXSEG01" | taille | description JSON (codec, résolution, extradata, heure UTC)
puis, pour chaque paquet : en-tête de 32 octets | données
```

Un segment se suffit à lui-même : après un plantage, il se relit seul. Un fichier coupé net reste lisible jusqu'au dernier paquet complet.

Le buffer est écrit avec l'attribut « temporaire » : Windows garde ces fichiers en cache et évite des écritures physiques quand il a de la mémoire libre. Ordre de grandeur sur disque : 7 Go par heure en 1080p60 qualité Standard, remplacés au fur et à mesure. Le mode RAM évite toute écriture.

## Choix des bibliothèques

| Besoin | Choix | Licence | Pourquoi | Écarté |
|---|---|---|---|---|
| Encodage, MP4, montage | **FFmpeg 8.1**, build partagé LGPL de BtbN | LGPL 2.1+ | Une seule dépendance pour AMF, NVENC et QSV avec textures D3D11, le MP4, puis tout l'éditeur | *Media Foundation* : réglages inégaux selon les pilotes. *SDK AMF/NVENC/QSV en direct* : trois intégrations à maintenir |
| Structures FFmpeg | **FFmpeg.AutoGen.Abstractions** | MIT | Structures générées depuis les en-têtes. Les appels natifs sont déclarés à la main, compatibles AOT | *FFmpeg.AutoGen* complet : chargement par délégués |
| Win32, Direct3D 11 | **TerraFX.Interop.Windows** | MIT | Mêmes noms que la doc Microsoft, aucune allocation, retiré par AOT si inutilisé | *Vortice* : objets gérés à chaque appel. *SharpDX* : abandonné |
| Capture | **Projection Windows SDK** (C#/WinRT) | MIT | API officielle | *Desktop Duplication* : un seul écran entier, pas de fenêtre |
| Commande vocale | **Vosk**, petits modèles français et anglais | Apache 2.0 | Le seul essayé qui comprenne le français de façon fiable avec une liste de phrases fermée | *sherpa-onnx* : pas de détecteur français utilisable. *Reconnaissance Windows* : dépend du pack vocal de chaque PC |
| Installateur, mises à jour | **Velopack** | MIT | Installation sans droits admin, mises à jour différentielles depuis GitHub Releases | *Inno Setup*, *MSIX* : mises à jour à écrire soi-même, ou signature obligatoire |
| Interface | **Avalonia** | MIT | Rendu vérifiable en CI sans écran, démarrage rapide, compatible AOT | *WPF* : pas d'AOT. *WinUI 3* : runtime à installer |
| Tests | **xUnit v3** | Apache 2.0 | Standard | |

### Respect de la LGPL

Les DLL de FFmpeg sont livrées telles quelles, à côté de l'exécutable, et remplaçables. Le build utilisé exclut les composants GPL (x264, x265). La version et l'empreinte exactes sont dans `build/ffmpeg.json`, la licence est jointe à l'installation.

Les brevets H.264 et HEVC sont un sujet distinct de la licence logicielle. ARX REWIND utilise l'encodeur du GPU ou celui de Windows, et n'embarque pas x264.

## Encodeurs

Ordre d'essai : le fabricant du GPU **qui affiche le jeu**, puis les autres, puis le logiciel avec un avertissement visible.

| GPU | H.264 | HEVC | AV1 | Transfert |
|---|---|---|---|---|
| AMD | `h264_amf` | `hevc_amf` | `av1_amf` (RX 7000+) | texture D3D11 |
| NVIDIA | `h264_nvenc` | `hevc_nvenc` | `av1_nvenc` (RTX 40+) | texture D3D11 |
| Intel | `h264_qsv` | `hevc_qsv` | `av1_qsv` (Arc, Core Ultra) | texture D3D11 convertie en surface QSV, sinon mémoire |
| Aucun | `h264_mf` (Microsoft) | | | mémoire |

Un Ryzen 9000 contient aussi un petit GPU AMD. L'agent choisit la carte reliée à l'écran du jeu, pas la première de la liste.

## Limites connues

- **Windows 10** affiche un liseré jaune autour de la fenêtre capturée. Seul Windows 11 permet de le retirer.
- **Plein écran exclusif** : certains anciens jeux n'y livrent aucune image à Windows. L'agent bascule alors sur la capture de l'écran.
- **Clip légèrement plus long que demandé** : il commence à l'image clé précédente, au plus 2 s avant.
