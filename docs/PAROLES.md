# Recherche par la parole : choix du moteur

Mesuré le 1er janvier 2027. **Moteur retenu : Parakeet TDT 0.6B v3** (NVIDIA), lancé par sherpa-onnx. Tout se passe sur ton PC.

## Comparatif

20 phrases de joueurs, dites par quatre voix de synthèse françaises. Une fois au calme, une fois dans un bruit de jeu imité (bruit rose et impacts, 8 dB sous la voix). Deux fils de calcul, sous Linux. L'erreur compte les mots faux, oubliés ou ajoutés.

| Moteur | Erreurs au calme | Erreurs dans le bruit | Vitesse | RAM | Taille |
|---|---|---|---|---|---|
| **Parakeet TDT 0.6B v3** | **2,7 %** | **5,3 %** | 20 fois le temps réel | 828 Mo | 671 Mo |
| Canary 180M Flash | 6,6 % | 12,0 % | 10 fois | 440 Mo | 198 Mo |
| Vosk, petit modèle français | 7,3 % | 14,3 % | 2 fois | 248 Mo | déjà installé |
| Whisper base | 12,8 % | 20,7 % | 5 fois | 449 Mo | 160 Mo environ |

Les moteurs ont été mesurés deux par deux en même temps : les vitesses servent à comparer, pas à prédire. **Aucune vraie voix n'a été essayée**, ni l'accent, ni les cris, ni l'argot au-delà de ces phrases.

Exemple, dans le bruit : « Oh mais quel clutch, t'es un monstre ! »

- Parakeet : *Oh mais quel clutch, t'es un monstre !*
- Vosk : *oh et quel cliché de un monstre*
- Whisper base : *Oh mais quel cluches des enmonstres ?*

## Ce que cela implique

- **Téléchargement à part** : 488 Mo, une seule fois, depuis les réglages. L'installateur ne grossit que de 20 Mo environ. Le fichier vient de GitHub, son empreinte est vérifiée, et un téléchargement coupé reprend.
- **Un programme à part**, `ArxTexte.exe`. Il prend près de 1 Go de RAM pendant l'analyse, puis rend tout.
- **Jamais pendant une partie.** Il ne travaille que si la fenêtre est ouverte. Un jeu démarre : il s'arrête en quelques secondes, et reprendra ce clip plus tard.
- **Le micro et Discord sont lus séparément**, sans le son du jeu. Sur le clip d'essai, deux personnes parlent en même temps : les deux phrases sont complètes. Avec le seul mélange, la seconde disparaît.
- **Instants** : le moteur date chaque syllabe. Un détecteur de voix (Silero) écarte d'abord les silences.

## Limites

- Un mot rare ou un pseudo sera souvent mal écrit. **Corriger le texte**, dans l'éditeur, répare aussi la recherche.
- La recherche accepte une lettre de différence dans les mots de cinq lettres ou plus, pas davantage.
- Les chiffres s'écrivent souvent en chiffres : cherche « 30 secondes » plutôt que « trente secondes ».
- Parakeet reconnaît 25 langues et choisit seul. Il peut se tromper de langue sur un mot isolé.
