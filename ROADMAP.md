# Feuille de route

Règle du projet : on ne passe au jalon suivant qu'après un essai sur un vrai PC de jeu ([TESTS_PC.md](TESTS_PC.md)).

Légende : ✅ écrit et vérifié en CI · 🖥️ à confirmer sur PC · ⏳ pas commencé

| Jalon | Contenu | État |
|---|---|---|
| **1. Socle** | Agent, capture, encodage matériel, replay buffer, F8, enregistrement manuel, captures d'écran, détection du jeu, installateur, mises à jour, mesure RAM/CPU | 🖥️ |
| **2. Son et bibliothèque** | Pistes séparées jeu / micro / Discord, réglages micro (périphérique, vumètre, gain, réduction de bruit, push-to-talk), première interface : bibliothèque, miniatures, recherche, favoris, tags, limite de disque et purge, page de réglages | ⏳ |
| **3. Éditeur et partage** | Découpe sur timeline, volume par piste, fusion, texte, ralenti, recadrage 9:16, export sans ré-encodage, export sous taille cible (10 Mo), copie en un clic | ⏳ |
| **4. Voix** | Comparatif sherpa-onnx / Windows / Vosk mesuré, « Arx, clip ça », « clip that », phrases personnalisables, commandes avancées (durée libre, marquer, supprimer le dernier) | ⏳ |
| **5. Finitions** | Interface complète FR/EN, animations, premier lancement guidé, accessibilité | ⏳ |
| **6. Multi-POV** | Synchronisation par horodatage puis analyse audio, écran partagé, changement de caméra, échange par fichiers | ⏳ |
| **7. Recherche par la parole** | Transcription hors ligne après la partie, recherche au mot près, sous-titres animés | ⏳ |
| **8. Best-of auto** | Montage proposé en fin de session, calé sur une musique importée, entièrement modifiable | ⏳ |
| **9. Bouclier de partage** | OCR avant export (e-mails, IP, notifications, pseudos), floutage validé zone par zone | ⏳ |
| **10. Télémétrie** | FPS et frametime via ETW / PresentMon, graphe sur la timeline | ⏳ |

`DIFFERENCIATION.md` (comparaison avec Medal, Outplayed, SteelSeries Moments, NVIDIA et AMD) sera écrit avant la première fonction signature, donc au début du jalon 4.

## Ce que le jalon 1 ne fait pas encore

- **Les clips sont muets.** Le son arrive au jalon 2.
- **Pas de fenêtre d'interface.** Tout se règle depuis l'icône près de l'horloge.
- **HDR** : l'image est convertie en SDR. Pas d'enregistrement HDR natif.
- **ARM64** : non pris en charge.

## Préparé dès maintenant pour la suite

- Chaque clip contient l'heure UTC exacte de sa première image : le Multi-POV (jalon 6) pourra déjà s'en servir sur les clips du jalon 1.
- Le format des segments du buffer accepte plusieurs flux : l'audio s'ajoutera sans le refondre.
