# Feuille de route

Les jalons 1 à 10 ont été enchaînés sans essai sur un vrai PC de jeu : cet essai reste à faire ([TESTS_PC.md](TESTS_PC.md)).

Légende : ✅ écrit et vérifié en CI · 🖥️ à confirmer sur PC · ⏳ pas commencé

| Jalon | Contenu | État |
|---|---|---|
| **1. Socle** | Agent, capture, encodage matériel, replay buffer, F8, enregistrement manuel, captures d'écran, détection du jeu, installateur, mises à jour, mesure RAM/CPU | 🖥️ |
| **2. Son et bibliothèque** | Pistes séparées jeu / micro / Discord, réglages micro (périphérique, vumètre, gain, réduction de bruit, push-to-talk), première interface : bibliothèque, miniatures, recherche, favoris, tags, limite de disque et purge, page de réglages | 🖥️ |
| **3. Éditeur et partage** | Découpe sur timeline, volume par piste, fusion, texte, ralenti, recadrage 9:16, export sans ré-encodage, export sous taille cible (10 Mo), copie en un clic | 🖥️ |
| **4. Voix** | Comparatif sherpa-onnx / Windows / Vosk mesuré, « Arx, clip ça », « clip that », phrases personnalisables, commandes avancées (durée libre, marquer, supprimer le dernier) | 🖥️ Mesures et choix dans [docs/VOIX.md](docs/VOIX.md) |
| **5. Finitions** | Interface complète FR/EN, animations, premier lancement guidé, clavier et lecteurs d'écran | 🖥️ |
| **6. Multi-POV** | Synchronisation par horodatage puis analyse audio, écran partagé, changement de caméra, échange par fichiers | 🖥️ Mesures et limites dans [docs/MULTI-POV.md](docs/MULTI-POV.md) |
| **7. Recherche par la parole** | Transcription hors ligne après la partie, recherche au mot près, sous-titres animés | 🖥️ Mesures et choix dans [docs/PAROLES.md](docs/PAROLES.md) |
| **8. Best-of auto** | Montage proposé en fin de session, calé sur une musique importée, entièrement modifiable | 🖥️ Méthode et limites dans [docs/BEST-OF.md](docs/BEST-OF.md) |
| **9. Bouclier de partage** | OCR avant export (e-mails, IP, notifications, pseudos), floutage validé zone par zone | 🖥️ Fait avant le jalon 6 : c'est la fonction la plus nouvelle |
| **10. Télémétrie** | FPS et frametime via ETW / PresentMon, graphe sur la timeline | 🖥️ Demande une autorisation Windows, une seule fois |

[DIFFERENCIATION.md](DIFFERENCIATION.md) compare ces fonctions avec Medal, Outplayed, SteelSeries Moments, NVIDIA et AMD. Il propose de faire passer le bouclier de partage et la recherche par la parole avant le Multi-POV.

## Limites connues

- **Texte** : un seul, affiché pendant tout le montage, en bas de l'image.
- **Montage non rouvrable** : l'export est un nouveau fichier. L'original n'est jamais modifié, mais les réglages du montage ne sont pas gardés.
- **Bouclier de partage** : deux images par seconde sont lues. Un texte affiché moins d'une demi-seconde, très petit ou stylisé peut lui échapper.
- **HDR** : l'image est convertie en SDR. Pas d'enregistrement HDR natif.
- **ARM64** : non pris en charge.

## Préparé dès maintenant pour la suite

- Chaque clip contient l'heure UTC exacte de sa première image : le Multi-POV s'en sert aussi sur les clips du jalon 1.
- L'heure exacte de chaque piste est conservée : la synchronisation par le son pourra s'appuyer sur la piste du jeu seule.
