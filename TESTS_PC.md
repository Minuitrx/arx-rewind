# Tests à faire sur un vrai PC · version 0.8.0

La CI vérifie ce qui peut l'être sur une machine sans carte graphique ni carte son. Le reste demande un vrai PC de jeu : c'est cette liste.

- **Partie A, une heure** : à faire sur n'importe quel PC, par exemple celui d'un ami.
- **Partie B** : à faire sur ton PC, quand tu y seras.

Si un test échoue, note son numéro et continue.

## Ce qui est déjà vérifié, et ce qui ne l'est pas

| Vérifié automatiquement | Jamais essayé |
|---|---|
| Installation et désinstallation silencieuses | Encodage par une carte AMD, NVIDIA ou Intel |
| F8, Maj+F8, cinq appuis de suite : aucun clip perdu | Un vrai jeu, un anti-cheat, l'impact sur les FPS |
| Le clip s'arrête à moins de 150 ms de l'appui | Le plein écran exclusif, un écran HDR |
| Les quatre pistes de son existent dans le clip | **Leur contenu : son du jeu, micro et Discord réels** |
| Le son calculé reste calé sur l'image, coupe comprise | Le décalage réel entre l'image et le son |
| Bibliothèque, recherche, favoris, purge | Le vumètre et la réduction de bruit avec un vrai micro |
| Découpe, volumes, ralenti, texte, 9:16, fusion, taille cible | L'export par la carte graphique, sa vitesse |
| Voix : phrases de synthèse, en français et en anglais | **Voix : une vraie personne, un vrai micro, du bruit** |
| Bouclier : textes dessinés par le test, lus par Windows | **Bouclier : un vrai jeu, sa police, son décor** |
| Paroles : deux voix de synthèse, retrouvées au bon instant | **Paroles : de vraies voix, des cris, de l'argot** |
| Multi-POV : deux joueurs simulés, calés à moins de 30 ms | **Multi-POV : une vraie conversation Discord** |
| Best-of : clips et rythmes de synthèse | **Best-of : une vraie soirée, une vraie musique** |
| FPS : un programme Direct3D figé exprès, retrouvé au bon instant | **FPS : un vrai jeu, et l'autorisation sur un compte normal** |
| | Le son de l'aperçu, le collage dans Discord |
| RAM de l'agent sous 150 Mo, sans pilote graphique | La même RAM avec un pilote graphique |

## À me renvoyer

1. Le fichier zip : clic droit sur l'icône › **Aide et diagnostic › Exporter les journaux**.
2. Les numéros des tests ratés, avec une phrase sur ce que tu as vu.
3. La carte graphique du PC utilisé.

---

# Partie A · une heure, sur n'importe quel PC

## 1. Installer

1. Télécharge `ARX-REWIND-Installateur.exe` depuis [Releases](https://github.com/Minuitrx/arx-rewind/releases/latest) et lance-le.
2. Écran bleu : **Informations complémentaires** › **Exécuter quand même**.

- [ ] Aucune demande de droits administrateur
- [ ] Une orbite apparaît près de l'horloge et la fenêtre ARX REWIND s'ouvre sur un accueil en trois étapes
- [ ] L'accueil va au bout, l'orbite tourne sans saccade entre les étapes
- [ ] Les textes sont nets, rien ne dépasse
- [ ] Fermer la fenêtre laisse l'icône en place. Un clic gauche la rouvre, un clic droit ouvre le menu

## 2. Préparer le son

Dans **Réglages › Son** :

- [ ] Le bon micro est dans la liste. **Tester le micro** : la ligne bouge quand tu parles
- [ ] Le volume du micro change bien le niveau affiché

## 3. Premier clip

Ferme Medal et les autres logiciels de capture. Rejoins un salon vocal Discord avec quelqu'un, **préviens-le que sa voix est enregistrée**, puis lance un jeu en **plein écran fenêtré**.

- [ ] Le message « Prêt · F8 pour garder un moment » apparaît
- [ ] **Aucun** message « Encodage par le processeur »
- [ ] Parle, fais parler l'autre, joue 40 s, puis F8 : un son court, puis « Clip enregistré »
- [ ] Le clip apparaît dans la bibliothèque, dans le bon jeu
- [ ] L'image est fluide, avec de bonnes couleurs

## 4. Le son du clip

Ouvre le clip dans ARX REWIND et lance la lecture (**Espace**).

- [ ] On entend le jeu, ta voix et celle de l'autre
- [ ] Un bruit visible, par exemple un tir, tombe en même temps que l'image
- [ ] Aucun craquement ni trou
- [ ] Mets **Micro** à zéro : ta voix disparaît, le reste continue. Même essai avec **Discord**
- [ ] Musique ouverte dans un navigateur pendant le jeu : elle n'est **pas** dans le clip

## 5. Monter et partager

- [ ] Tire les deux poignées blanches : l'image suit
- [ ] **Exporter** sans rien changer d'autre : « Exporté sans perte », en quelques secondes au plus
- [ ] **9:16**, **Fond flou**, un texte, vitesse **×½** : l'aperçu montre le résultat, et l'export lui ressemble
- [ ] **Copier en moins de 10 Mo**, puis Ctrl+V dans Discord : la vidéo part et se lit dans la conversation

## 6. F8 ne se perd jamais

- [ ] F8 en courant (Maj enfoncée), puis accroupi (Ctrl enfoncé) : un clip à chaque fois
- [ ] Cinq F8 espacés de 2 s : cinq clips
- [ ] Quitte le jeu, puis F8 dans les 30 s : le clip est gardé

## 7. RAM et processeur

En partie, clic droit sur l'icône › **Aide et diagnostic › Mesurer RAM et CPU**. Reviens dans le jeu et joue une minute.

- [ ] Le rapport affiche « Budget de 150 Mo **TENU** »
- [ ] Note : RAM privée maximum ______ Mo, CPU moyen ______ %, encodeur ______ %

**Ce test est le seul qui dit si le budget est tenu** : la CI mesure sans pilote graphique.

## 8. La voix

Dans **Réglages › Voix**, active la commande vocale. Relance une partie.

- [ ] Le message de début de partie dit que le micro écoute, et un petit micro apparaît sur l'icône
- [ ] Dis 10 fois « **Arx, clip ça** », à ton volume habituel : ______ clips sur 10
- [ ] Le clip s'arrête juste avant ta phrase
- [ ] « **Arx, clip les deux dernières minutes** » après 3 min de jeu : le clip dure environ 2 min
- [ ] « **Arx, marque** », puis F8 : un trait blanc est posé au bon endroit dans l'éditeur
- [ ] « **Arx, supprime le dernier** », puis « **Arx, oui** » : le clip part à la corbeille
- [ ] Joue 20 min en parlant normalement : ______ clips créés sans que tu le demandes
- [ ] Coupe la commande vocale : le petit micro disparaît de l'icône

Les deux nombres sont les plus utiles de toute la liste : ils disent si la voix est assez fiable.

## 9. Cacher des infos privées

Mets ton pseudo dans **Réglages › Partage › Pseudos à repérer**. Ferme le jeu, puis ouvre un clip où il est visible.

- [ ] **Chercher dans l'image** : ton pseudo est trouvé, le contour orange est au bon endroit. Durée du clip ______ s, durée de la recherche ______ s
- [ ] **Flouter** : l'aperçu le cache, et il reste illisible dans le fichier exporté, du début à la fin
- [ ] **Tracer une zone** à la souris : elle est cachée elle aussi
- [ ] Avec un jeu lancé : la recherche refuse de démarrer et dit pourquoi
- [ ] Note les zones inutiles et les oublis : ______

## 10. Retrouver un clip par la parole

Dans **Réglages › Paroles**, clique sur **Télécharger** (488 Mo). Ferme le jeu et garde la fenêtre ouverte.

- [ ] Le téléchargement va au bout. Coupe le Wi-Fi au milieu, puis relance : il reprend
- [ ] « clips à écouter » apparaît à côté du nombre de fichiers, puis disparaît
- [ ] Cherche une phrase que tu te souviens avoir dite : le clip sort, et s'ouvre au bon moment
- [ ] Sur 10 phrases dites en jeu, ______ sont bien écrites (**Corriger le texte** les montre toutes)
- [ ] **Sous-titres › Tous** : les mots s'allument en même temps que les voix, dans l'aperçu et dans l'export
- [ ] Lance un jeu pendant l'écoute : `ArxTexte` disparaît du Gestionnaire des tâches en quelques secondes

## 11. La même action, deux vues

Il faut un ami qui a aussi ARX REWIND. Jouez ensemble en parlant sur Discord, puis appuyez tous les deux sur F8 après la même action.

- [ ] Chez lui : **Éditeur › Points de vue › Envoyer ma vue à un ami**, puis Ctrl+V dans Discord. Le fichier part
- [ ] Chez toi : **Ajouter la vue d'un ami**. Le message dit ______ (« Calé au son » est le meilleur)
- [ ] En **Partagé**, un tir ou une explosion arrive en même temps des deux côtés. Sinon, nombre de clics sur **Plus tôt** ou **Plus tard** pour y arriver : ______
- [ ] **Alterner les caméras** : les changements tombent à des moments logiques
- [ ] L'export est identique à l'aperçu

## 12. Le best-of

Il faut au moins 3 clips de la même soirée, et un fichier de musique.

- [ ] La bibliothèque propose le best-of. Il est prêt en ______ secondes
- [ ] Sur ______ plans, ______ montrent vraiment le bon moment
- [ ] Les coupes tombent sur la musique. Titre essayé : ______
- [ ] Raccourcis un plan, puis **Caler les coupes sur le rythme** : tout retombe en place
- [ ] La musique s'éteint doucement à la fin de l'export

## 13. Les FPS et les freezes

Ce test demande le mot de passe ou l'accord d'un administrateur du PC. Il ajoute ton compte à un groupe Windows. Sur le PC d'un ami, demande-lui d'abord.

1. **Réglages › Fluidité** : active la mesure, puis **Autoriser**. Accepte la demande de Windows.
2. Ferme la session Windows et rouvre-la.
3. Joue quelques minutes, puis F8. Ouvre le clip.

- [ ] Le graphe est là, sous la timeline
- [ ] Un jeu Vulkan ou OpenGL (Minecraft Java par exemple) a aussi son graphe, après 1 minute de jeu. Jeu essayé : ______
- [ ] La moyenne ressemble au compteur du jeu : ______ contre ______
- [ ] Un freeze ressenti en jeu apparaît en orange au bon endroit
- [ ] FPS du jeu sans la mesure : ______, avec : ______
- [ ] **Retirer l'autorisation** marche, si c'est le PC d'un ami

Exporte les journaux maintenant, avant de quitter le PC de ton ami.

---

# Partie B · sur ton PC

## 14. Anti-cheat

Commence par le jeu ou le compte auquel tu tiens le moins.

- [ ] Avec Vanguard (Valorant) : le jeu se lance, aucune alerte, une partie complète sans coupure
- [ ] F8 y fonctionne, l'image du clip n'est pas noire et le son du jeu est là
- [ ] Même chose avec Easy Anti-Cheat ou BattlEye, si tu en as un

## 15. Impact sur les FPS

Prends une scène répétable. Utilise le compteur de l'overlay AMD (Alt+R).

| | FPS moyen | 1 % bas |
|---|---|---|
| ARX REWIND quitté | | |
| ARX REWIND lancé | | |

- [ ] Aucune saccade nouvelle quand tu appuies sur F8

## 16. Affichage

- [ ] **Plein écran exclusif** : F8 fait un clip avec la bonne image
- [ ] **Alt+Tab** pendant une partie : au retour, le clip suivant fonctionne
- [ ] Jeu en **fenêtre** : ni la barre de titre ni le bureau dans le clip
- [ ] Écran en **HDR** : couleurs ni délavées ni brûlées

## 17. Son, cas particuliers

- [ ] Branche ou débranche le casque en pleine partie : le clip suivant a du son
- [ ] Lance Discord **après** le jeu : sa piste se remplit en quelques secondes
- [ ] **Appuyer pour parler** : ta voix n'est là que touche enfoncée, début du mot compris
- [ ] **Réduction de bruit** : le souffle baisse, ta voix reste naturelle

## 18. Bibliothèque

- [ ] Passe la souris sur une vignette : le clip défile
- [ ] Favori, titre et tags sont encore là après avoir fermé la fenêtre
- [ ] Supprimer envoie bien le fichier à la corbeille

## 19. Longue durée

- [ ] Session de 2 h ou plus : F8 marche encore, son toujours calé, RAM stable
- [ ] Mise en veille avec le jeu ouvert, réveil, 1 minute de jeu, F8 : clip correct
- [ ] Redémarre le PC : l'icône revient seule, sans ouvrir la fenêtre
