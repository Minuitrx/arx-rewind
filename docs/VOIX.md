# Commande vocale : comparatif des moteurs

Mesuré le 31 décembre 2026, sous Linux, sur un fil de processeur. **Aucune fonction vocale n'est livrée pour l'instant** : aucun moteur essayé n'est assez fiable en français.

## Méthode, et ses limites

- Voix **de synthèse** uniquement, puis mesure sur des voix que le réglage n'avait jamais vues.
- Phrases pièges : « Sérieux, clip ça, c'était énorme », « Max, marque la porte », « Vas-y, clique ça »…
- Pas de vraie voix, pas de vrai micro, pas de bruit de clavier. Les résultats réels seront sans doute moins bons.

## Résultats

| Moteur | RAM ajoutée | « Arx, clip ça » | « Arx, clip that » | Faux déclenchements | Licence du modèle |
|---|---|---|---|---|---|
| sherpa-onnx, dictée libre (Kroko FR et EN) | 277 Mo pour les deux langues | 0 sur 24 au mot près | 0 sur 8 au mot près, souvent « Arcs clipped » | non mesurés | Peu claire, à éviter |
| sherpa-onnx, détecteur anglais (gigaspeech, 3,3 M) | 43 à 54 Mo | 4 sur 24 au mieux dans le calme | **8 sur 8**, même avec du bruit | 0 sur 72 phrases | Apache 2.0 |
| sherpa-onnx, détecteur par phonèmes (3 M) | non mesurée | 8 sur 9 dans le calme, 6 sur 9 dans le bruit | non mesuré avec des mots-clés | **11 à 15 %** des phrases pièges | Non indiquée dans l'archive |
| Vosk, petit modèle français, grammaire fermée | non mesuré | non mesuré | non mesuré | non mesurés | Apache 2.0 annoncée |
| Reconnaissance de Windows | non mesuré | non mesuré | non mesuré | non mesurés | Incluse dans Windows |

## Ce qu'on en tire

1. **La dictée libre ne convient pas.** « Arx » n'est pas un mot connu : le moteur écrit « Arcs », « Art », « Ars Clip ». Elle coûte en plus trop de RAM.
2. **L'anglais est prêt à être intégré**, avec un très petit modèle.
3. **Le français demande un moteur entraîné en français et limité à quelques phrases.** Vosk est le meilleur candidat, mais son modèle n'a pas pu être téléchargé dans l'environnement de développement.
4. **La reconnaissance de Windows** dépend du pack vocal français installé sur chaque PC. Elle ne peut se mesurer que sous Windows.

## Règle avant de livrer

Moins d'un faux déclenchement par heure de jeu, et au moins 9 commandes reconnues sur 10, avec de vraies voix. L'écoute tournera dans un processus à part, fermé quand la voix est désactivée : la RAM de l'agent n'en dépendra pas.
