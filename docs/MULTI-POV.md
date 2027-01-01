# Multi-POV : comment les vues se calent

Mesuré le 1er janvier 2027.

## Le principe

1. **L'heure.** Chaque clip contient l'heure exacte de sa première image. Deux PC n'ont jamais exactement la même heure : cela donne une idée, pas un calage.
2. **Le son.** Ta voix est dans ton micro, puis, en retard, dans le Discord de ton ami. La sienne fait le chemin inverse. L'application trouve les deux écarts et prend le milieu : le retard de Discord s'annule.
3. Si vous ne parlez pas tous les deux, elle essaie le son du jeu, puis une seule voix, puis le mélange.

Pour comparer deux sons, elle ne regarde pas leur forme, que Discord déforme, mais ce qui **apparaît** dans 14 bandes de fréquences, toutes les 5 ms.

## Mesures

Scènes de 30 s **simulées** : quatre voix de synthèse, Discord imité (Opus 40 kbit/s, 50 à 280 ms de retard), bruit de jeu différent chez chacun, horloges décalées de 2 s au plus.

| Situation | Calage trouvé | Erreur habituelle | Pire erreur |
|---|---|---|---|
| Vous parlez tous les deux | 16 sur 16 | 9 ms | 15 ms |
| Pareil, sans aucune heure | 10 sur 10 | 8 ms | 12 ms |
| Personne ne parle, mêmes bruits de jeu | 16 sur 16 | 1 ms | 2 ms |
| Un seul parle | 16 sur 16, annoncé « à vérifier » | 72 ms | 154 ms |
| Rien en commun | 0 faux calage sur 76 | | |

Une image dure 17 ms à 60 images par seconde. **Aucune vraie conversation Discord n'a été essayée.** Le réducteur de bruit de Discord, un micro qui entend les enceintes ou une phrase coupée peuvent changer ces chiffres.

L'application n'affiche « Calé au son » que dans les trois premiers cas. Sinon elle demande de vérifier, et **Plus tôt** ou **Plus tard** décalent la vue de 50 ms.

## L'échange

**Envoyer ma vue à un ami** produit un fichier sous la taille choisie, 10 Mo par défaut. Il garde l'heure exacte et les pistes séparées. Dans l'essai, un fichier de 17 s réduit à 2 Mo se cale encore à moins de 30 ms. Rien ne passe par un serveur : tu colles le fichier où tu veux.

Un clip venu d'un autre logiciel fonctionne aussi, sans heure et avec une seule piste. Le calage est alors plus lent et moins sûr.

## Alterner les caméras

L'application montre la personne qui parle ou chez qui le jeu s'agite, avec des plans d'au moins 2,5 s. C'est une proposition : chaque plan reste un morceau à modifier. Le son vient toujours de ton clip, qui contient déjà la voix de tes amis.

## Limites

- Quatre vues au plus.
- Seules les 150 premières secondes de la partie gardée servent au calage.
- Une phrase répétée à l'identique, comme une annonce du jeu, rend le calage ambigu. L'application le signale.
