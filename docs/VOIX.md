# Commande vocale : choix du moteur et mesures

Mesuré le 31 décembre 2026 et le 1er janvier 2027. **Moteur retenu : Vosk**, avec son petit modèle français ou anglais. Il tourne sur ton PC, sans internet.

## À lire avant les chiffres

**Aucune vraie voix n'a encore été essayée.** Toutes les phrases viennent de voix de synthèse, sans vrai micro, sans clavier, sans cris. Les résultats réels seront sans doute moins bons. L'essai est décrit dans [TESTS_PC.md](../TESTS_PC.md).

## Résultats du moteur retenu

Mesurés avec le code de l'application, sous Linux.

| | Français | Anglais |
|---|---|---|
| Commandes comprises, au calme | 30 sur 30 | 60 sur 60 |
| Commandes comprises, avec du bruit (10 dB) | 29 sur 30 | 59 sur 60 |
| Phrases pièges qui déclenchent à tort | 0 sur 144, au calme comme dans le bruit | 0 sur 60, au calme comme dans le bruit |
| Parole continue sans commande | 0 déclenchement en 21 min | 0 déclenchement en 40 min |
| Calcul | environ 3 % d'un seul cœur | environ 3 % d'un seul cœur |

Exemples de pièges : « Sérieux, clip ça, c'était énorme », « Max, marque la porte », « Did you clip that? ».

Une heure sans déclenchement ne prouve pas qu'il n'y en aura jamais. Cela indique un rythme faible, sur ce type de parole.

## Comparatif

| Moteur | RAM | « Arx, clip ça » | « Arx, clip that » | Faux déclenchements | Verdict |
|---|---|---|---|---|---|
| **Vosk**, liste fermée de phrases | 113 à 118 Mo sous Windows (environ 180 Mo sous Linux), dans un programme à part | 30 sur 30 | 60 sur 60 | Voir plus haut | **Retenu.** Apache 2.0 |
| sherpa-onnx, dictée libre (Kroko) | 277 Mo pour deux langues | 0 sur 24 au mot près | 0 sur 8 au mot près | Non mesurés | « Arx » n'est pas un mot connu. Licence du modèle peu claire |
| sherpa-onnx, détecteur anglais (gigaspeech) | 43 à 54 Mo | 4 sur 24 au mieux | 8 sur 8 | 0 sur 72 phrases | Le plus léger, mais pas de français |
| sherpa-onnx, détecteur par phonèmes | Non mesurée | 8 sur 9 au calme, 6 sur 9 dans le bruit | Non mesuré | 11 à 15 % des pièges | Trop d'erreurs |
| Reconnaissance de Windows | **Non mesurée** | | | | Dépend d'un pack vocal installé ou non sur chaque PC. Écartée pour cette raison, pas sur des chiffres |

Les jeux d'essai ne sont pas identiques d'un moteur à l'autre : les écarts sont nets, mais la comparaison n'est pas au pour cent près.

## Comment « Arx » est reconnu

Le mot n'existe pas dans le dictionnaire du moteur. Il l'entend comme « arc », « arte » ou « arcs ». Ces voisins sont acceptés, à trois conditions qui évitent les erreurs :

1. une commande complète suit immédiatement ;
2. rien n'est dit après elle ;
3. un silence d'au moins 0,3 s la sépare de ce qui précède.

Des phrases ordinaires proches des commandes (« clip ça c'était », « marque la ») font aussi partie de la liste. Sans elles, le moteur ramènerait tout à une commande : 9 % des pièges passaient.

## Ce que la voix coûte

- **Éteinte** (réglage de départ) : rien. Le programme `ArxVoix.exe` n'est pas lancé, le micro n'est pas écouté.
- **Allumée** : `ArxVoix.exe` ne vit que pendant une partie. Mesuré sous Windows en CI, sans vrai micro : 113 Mo de RAM au repos, 118 Mo au plus après une phrase, en plus de l'agent. Windows affiche aussi jusqu'à 641 Mo de mémoire « réservée » (engagée) : la bibliothèque de calcul du moteur réserve des blocs de 128 Mo au chargement et les laisse presque vides. Aucun réglage trouvé ne l'évite.
- **Sur le disque** : le moteur et les deux langues ajoutent environ 180 Mo une fois installés. Ils sont dans l'installateur, pour que rien ne dépende d'un téléchargement plus tard.
- **Buffer** : avec la voix et le buffer sur disque, les cinq dernières minutes sont gardées, pour que « les deux dernières minutes » soit possible.

## Vie privée

Le son du micro reste dans la mémoire d'`ArxVoix.exe`, le temps d'être analysé. Il n'est ni écrit ni envoyé. Le journal ne note que les commandes comprises, jamais le reste.

Quand l'écoute est active, un petit micro s'ajoute à l'icône près de l'horloge, et le message de début de partie le rappelle. Il n'y a pas de voyant permanent par-dessus le jeu : une fenêtre toujours affichée empêche Windows de donner au jeu l'accès direct à l'écran, ce qui coûte de la latence et parfois des FPS.

## Données d'essai

Les phrases de `tests/donnees/voix` sont produites avec les voix Piper `fr_FR-siwis` (corpus SIWIS, CC BY 4.0) et `en_US-libritts_r` (corpus LibriTTS-R, CC BY 4.0).
