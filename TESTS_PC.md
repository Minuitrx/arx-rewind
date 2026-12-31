# Tests à faire sur ton PC · jalon 1

La CI vérifie ce qui peut l'être sur une machine sans carte graphique. Le reste demande un vrai PC de jeu : c'est cette liste.

**Durée : environ 40 minutes.** Fais au moins les tests marqués ⭐, dans l'ordre. Si l'un échoue, note son numéro et continue.

## Déjà vérifié sans toi

À chaque version, la CI installe l'application sur un vrai Windows, lance un faux jeu qui affiche l'heure en code-barres, simule les touches et relit les clips image par image.

| Vérifié en CI | Jamais essayé |
|---|---|
| Installation et désinstallation silencieuses | Encodage par une carte AMD, NVIDIA ou Intel |
| F8, Maj+F8, cinq appuis de suite : aucun clip perdu | Un vrai jeu, un anti-cheat |
| Le clip s'arrête à moins de 150 ms de l'appui | L'impact sur les FPS |
| Enregistrement manuel, capture d'écran | Le plein écran exclusif, un écran HDR |
| F8 après la fermeture du jeu, changement de résolution | L'icône et le menu affichés pour de vrai |
| RAM sous 150 Mo, sans pilote graphique | La RAM avec un pilote graphique, la mise en veille |

## À me renvoyer à la fin

1. Le fichier zip : clic sur l'icône › **Aide et diagnostic › Exporter les journaux**. Il contient aussi les rapports de mesure.
2. Les numéros des tests ratés, avec une phrase sur ce que tu as vu.
3. Les chiffres du test 7 (FPS avec et sans ARX REWIND).

---

## 1. Installation ⭐

1. Télécharge `ARX-REWIND-Installateur.exe` depuis [Releases](https://github.com/Minuitrx/arx-rewind/releases/latest) et lance-le.
2. Écran bleu : **Informations complémentaires** › **Exécuter quand même**.

- [ ] Aucune demande de droits administrateur
- [ ] Une orbite grise apparaît près de l'horloge, nette, pas floue
- [ ] Un message « ARX REWIND est prêt » s'affiche en haut à droite, puis disparaît
- [ ] Un clic sur l'icône ouvre le menu

## 2. Premier clip ⭐

Ferme Medal et les autres logiciels de capture pour ce test. Lance un jeu en **plein écran fenêtré**.

- [ ] Le message « Prêt · F8 pour garder un moment » apparaît en quelques secondes
- [ ] L'icône a maintenant un point orange
- [ ] **Aucun** message « Encodage par le processeur » : la RX 6800 est utilisée
- [ ] Après 40 s de jeu, F8 : un son court tout de suite, puis « Clip enregistré »
- [ ] Le clip est dans **Vidéos › ARX REWIND › (nom du jeu)** et le nom du jeu est juste
- [ ] La vidéo est fluide, nette, avec de bonnes couleurs
- [ ] Elle se termine à l'instant où tu as appuyé, à une fraction de seconde près
- [ ] Elle n'a pas de son : c'est normal à ce jalon

## 3. F8 ne se perd jamais ⭐

- [ ] F8 en courant (Maj enfoncée), puis accroupi (Ctrl enfoncé) : un clip à chaque fois
- [ ] Cinq F8 espacés de 2 s : cinq clips
- [ ] Deux F8 très rapprochés (moins d'une seconde) : un seul clip, c'est voulu
- [ ] Quitte le jeu, puis F8 dans les 30 s : le clip est gardé
- [ ] F8 sur le bureau, plus de 2 minutes après : son différent et message « Rien à garder »
- [ ] Relance Medal, puis F8 en jeu : ARX REWIND fait quand même son clip

## 4. Anti-cheat ⭐

Commence par un jeu ou un compte auquel tu tiens le moins.

- [ ] Avec Vanguard (Valorant) : le jeu se lance, aucune alerte, une partie complète sans coupure
- [ ] F8 y fonctionne et l'image du clip n'est pas noire
- [ ] Même chose avec un jeu protégé par Easy Anti-Cheat ou BattlEye, si tu en as un

## 5. Modes d'affichage

- [ ] **Plein écran exclusif** : F8 fait un clip avec la bonne image. Le message peut rester invisible, le son suffit
- [ ] **Alt+Tab** pendant une partie : au retour, le clip suivant fonctionne
- [ ] Jeu en **fenêtre** : le clip ne montre ni la barre de titre ni le bureau
- [ ] Change la résolution dans le jeu : le clip suivant est correct
- [ ] Si ton écran est en **HDR** : les couleurs du clip ne sont ni délavées ni brûlées

## 6. RAM et processeur ⭐

En partie, clic sur l'icône › **Aide et diagnostic › Mesurer RAM et CPU**. Reviens dans le jeu et joue une minute.

- [ ] Le rapport affiche « Budget de 150 Mo **TENU** »
- [ ] Note : RAM privée maximum ______ Mo, CPU moyen ______ %, encodeur ______ %

La mesure de la CI est faite sans pilote AMD. **Ce test est donc le seul qui dit si le budget est tenu.**

## 7. Impact sur les FPS ⭐

Prends une scène répétable : un benchmark intégré, ou le même endroit sans bouger. Utilise le compteur de l'overlay AMD (Alt+R).

| | FPS moyen | 1 % bas |
|---|---|---|
| ARX REWIND quitté | | |
| ARX REWIND lancé | | |

- [ ] Aucune saccade nouvelle quand tu appuies sur F8

## 8. Autres actions

- [ ] **Alt+F9** : l'icône change, l'enregistrement démarre. Encore **Alt+F9** : fichier de la bonne durée
- [ ] **Alt+F10** : une image PNG à la taille du jeu
- [ ] **Raccourcis › Touche de clip** : choisis une autre touche, elle marche tout de suite, et l'ancienne ne fait plus rien
- [ ] **Durée des clips › 2 min** : après 2 minutes de jeu, le clip dure bien 2 minutes
- [ ] **Général › Changer le dossier des clips** : le clip suivant va au bon endroit
- [ ] **Général › Langue › English** : le menu passe en anglais

## 9. Longue durée ⭐

- [ ] Une session de 2 h ou plus : F8 fonctionne encore à la fin
- [ ] Relance la mesure du test 6 : la RAM n'a pas grimpé
- [ ] Mets le PC en veille avec le jeu ouvert, réveille-le, joue 1 minute, F8 : clip correct
- [ ] Redémarre le PC : l'icône revient toute seule

## 10. Chez un ami

Utile avec une carte **NVIDIA** ou **Intel** : je n'ai aucun moyen de les tester.

- [ ] Tests 1 et 2. Pas de message « Encodage par le processeur »
- [ ] Son zip de journaux

