<p align="center"><img src="assets/icon.svg" width="96" alt=""></p>
<h1 align="center">ARX REWIND</h1>
<p align="center">Tu fais une action. Tu appuies sur F8. Elle est gardée.</p>

---

ARX REWIND garde en permanence les dernières secondes de ton jeu. Quand il se passe quelque chose, **F8** en fait un clip. Il attend près de l'horloge, sans compte et sans publicité. Sa fenêtre ne s'ouvre que si tu la demandes.

> **Version de test.** Elle est vérifiée automatiquement sous Windows, mais pas encore sur un vrai PC de jeu. [Ce qui reste à vérifier](TESTS_PC.md) · [Ce qui est prévu](ROADMAP.md)

## Installer

1. Télécharge **`ARX-REWIND-Installateur.exe`** depuis la [dernière version](https://github.com/Minuitrx/arx-rewind/releases/latest).
2. Lance-le. Pas besoin de droits administrateur.
3. Windows affiche un écran bleu « **Windows a protégé votre ordinateur** ». Clique sur **Informations complémentaires**, puis **Exécuter quand même**.
4. Une petite orbite apparaît près de l'horloge. Si tu ne la vois pas, clique sur la flèche **^** et fais-la glisser dans la barre.

Il faut Windows 10 (22H2) ou Windows 11, en 64 bits.

### Pourquoi cet écran bleu ?

SmartScreen, le filtre de Windows, bloque par défaut toute application **non signée** que peu de gens ont téléchargée. Signer une application demande un certificat payant, que ce projet gratuit n'a pas. Le message veut dire « éditeur inconnu ». Il ne veut pas dire « virus trouvé ».

Tu n'es pas obligé de me croire sur parole :

- tout le code est public, ici même ;
- l'installateur est fabriqué par GitHub, pas sur mon PC : [voir les fabrications](https://github.com/Minuitrx/arx-rewind/actions) ;
- chaque version affiche son empreinte SHA-256. Pour vérifier ton fichier, ouvre PowerShell dans le dossier de téléchargement :
  ```powershell
  Get-FileHash .\ARX-REWIND-Installateur.exe
  ```

Si l'empreinte est différente, ou si le fichier vient d'ailleurs que de cette page, ne l'ouvre pas.

## Utiliser

| Touche | Effet |
|---|---|
| **F8** | Garde les 30 dernières secondes |
| **Alt + F9** | Démarre ou arrête un enregistrement |
| **Alt + F10** | Capture d'écran |

**Clic gauche** sur l'icône : la fenêtre, avec tes clips, l'éditeur et tous les réglages. **Clic droit** : un menu rapide.

Les clips sont dans **Vidéos › ARX REWIND**, un dossier par jeu.

### Couper et envoyer sur Discord

1. Clique sur un clip, puis tire les deux poignées blanches.
2. **Copier en moins de 10 Mo**.
3. **Ctrl + V** dans la conversation.

**Exporter** garde le montage dans ta bibliothèque. Une simple coupe ne perd aucune qualité. Un texte, un ralenti ou un format 9:16 demande un ré-encodage.

### Retrouver un clip par ce que tu as dit

Dans **Réglages › Paroles**, télécharge la reconnaissance des paroles (488 Mo, une seule fois). Ensuite, tape « quel clutch » dans la recherche : le clip s'ouvre au bon moment.

Dans l'éditeur, **Sous-titres** affiche les paroles dans la vidéo, mot à mot. Une erreur ? **Corriger le texte**.

Tes clips sont écoutés sur ton PC, quand la fenêtre est ouverte, et jamais pendant une partie.

### Monter la même action vue par tes amis

Dans l'éditeur, **Points de vue › Ajouter la vue d'un ami** : choisis son clip, les deux vues se calent toutes seules. Choisis ensuite **Partagé**, **Incrusté**, ou laisse **Alterner les caméras** proposer un montage.

Pour donner ta vue à un ami : **Envoyer ma vue à un ami**, puis Ctrl+V dans Discord.

### Faire un best-of de ta soirée

Après au moins 3 clips, la bibliothèque le propose. Choisis une durée et une musique de ton PC, puis retouche ce que tu veux dans l'éditeur.

### Voir tes freezes

Active **Réglages › Fluidité › Mesurer les FPS en jeu**, puis **Autoriser**. Windows demande une confirmation d'administrateur, une seule fois. Ferme ta session Windows et rouvre-la. Tes prochains clips auront leur graphe sous la timeline.

Si un autre outil de mesure tourne (CapFrameX, FrameView…), éteins-le : ils peuvent se gêner.

### Cacher tes infos privées

Dans l'éditeur, section **Infos privées** : **Chercher dans l'image**. ARX REWIND repère les e-mails, les adresses IP, les notifications Discord de Windows et les pseudos de ta liste (**Réglages › Partage**). Tu choisis **Flouter** ou **Laisser** pour chaque zone. **Tracer une zone** cache tout le reste.

Tout se passe sur ton PC. La recherche peut rater quelque chose : **regarde le clip avant de l'envoyer**.

### Le son

Le jeu, ton micro et Discord ont chacun leur piste. Tu peux donc couper ta voix après coup. Tout se règle dans **Réglages › Son**.

**Discord enregistre la voix des autres dans tes clips.** Préviens-les, ou désactive cette piste.

### La voix

Désactivée au départ. Active-la dans **Réglages › Voix**, puis dis en jeu :

| Phrase | Effet |
|---|---|
| **« Arx, clip ça »** | Garde le dernier moment |
| **« Arx, clip les deux dernières minutes »** | Garde jusqu'à cinq minutes |
| **« Arx, marque »** | Pose un repère, visible dans l'éditeur |
| **« Arx, supprime le dernier »** | Demande confirmation : réponds « Arx, oui » |

Fais une courte pause avant « Arx », et rien juste après la phrase. En anglais : « Arx, clip that », « Arx, mark ». Tu peux ajouter tes propres phrases.

Ton micro n'est écouté que pendant une partie, sur ton PC, et rien n'en sort. Un petit micro s'affiche alors sur l'icône.

### L'icône

L'icône change selon l'état :

| Icône | Signification |
|---|---|
| Orbite grise | En attente d'un jeu |
| Orbite avec un point orange | Prêt : F8 fonctionne |
| Point orange au centre | Enregistrement en cours |
| Deux arcs orange | La capture a un problème et redémarre |
| Petit micro blanc dans l'angle | La commande vocale écoute |

## Questions

**Est-ce que je risque un ban ?**
ARX REWIND n'injecte rien dans le jeu, ne lit pas sa mémoire et n'installe aucun pilote. L'image vient de la fonction de capture officielle de Windows. C'est la méthode la plus prudente possible, mais aucun éditeur d'anti-cheat ne donne de garantie écrite pour ce type d'outil. Je n'en promets donc pas.

**Mon jeu n'est pas détecté.**
Mets-le au premier plan, reviens sur le bureau, clic droit sur l'icône, puis **Jeux › Traiter … comme un jeu**.

**Il y a un cadre jaune autour du jeu.**
C'est Windows 10 qui l'impose aux captures. Seul Windows 11 permet de le retirer.

**Je vois le son de confirmation mais aucun message à l'écran.**
Le jeu est en plein écran exclusif. Passe-le en « plein écran fenêtré » pour voir les messages. Le son suffit à confirmer le clip.

**F8 sert déjà dans mon jeu.**
Change la touche dans **Réglages › Clips**.

**Mes clips, mon écran ou mon micro sont-ils envoyés quelque part ?**
Non. Tout reste sur ton PC. La seule connexion sert à chercher les mises à jour sur GitHub, et elle se désactive dans **Général**.

**Ça ne marche pas.**
Clic droit sur l'icône, puis **Aide et diagnostic › Exporter les journaux**, et envoie-moi le fichier zip créé sur ton bureau. Ton nom d'utilisateur Windows en est retiré.

**Désinstaller.**
Paramètres Windows › Applications › ARX REWIND. Tes clips restent. Pour effacer aussi les réglages, supprime le dossier `%LocalAppData%\ArxRewind`.

## Pour les curieux

- [ARCHITECTURE.md](ARCHITECTURE.md) : fonctionnement, choix techniques, licences
- [ROADMAP.md](ROADMAP.md) : la suite
- [TESTS_PC.md](TESTS_PC.md) : ce qui est vérifié, et ce qui reste à vérifier sur un vrai PC de jeu

FFmpeg est utilisé sous licence LGPL. Détail des composants dans [docs/LICENCES-TIERCES.md](docs/LICENCES-TIERCES.md).
