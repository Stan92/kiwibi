# Le bac à sable et le compte de démonstration

Pas encore de carte ? Kiwibi propose deux façons de l'essayer sans matériel.

## Le bac à sable

Le bac à sable ouvre un **espace d'essai** personnel : un vrai compte Kiwibi, avec quatre **cartes virtuelles** qui se comportent comme de vraies cartes. Elles envoient leurs mesures et leurs événements, et obéissent aux commandes que vous leur envoyez. Il ne demande ni carte ni inscription.

> Le bac à sable est un site à part, proposé par le service qui héberge Kiwibi. Il n'existe que si ce service l'a installé.

### Ouvrir un espace

1. Sur la page d'accueil du bac à sable (**Essayez Kiwibi, sans carte ni inscription**), entrez **votre adresse e-mail**, puis **Recevoir mon lien**.
2. Ouvrez le lien reçu : il vaut **30 minutes**. L'adresse ne sert qu'à vous envoyer ce lien, et à vous rendre votre espace si vous revenez ; elle part avec lui.
3. Kiwibi prépare votre espace et ses cartes, puis ouvre la page **Mon espace d'essai**.

Votre espace dure **24 heures**. Il est ensuite effacé automatiquement, avec tout ce qu'il contient. **Effacer mon espace maintenant** l'efface tout de suite. Le nombre d'espaces ouverts en même temps est limité : si le bac à sable est complet, revenez plus tard.

### Ce qu'il contient

- **Un compagnon de salon** : température, humidité, qualité de l'air, messages et dessins ;
- **une montre** : radio, réveils, cadran et luminosité ;
- **une caméra** : mouvements, personnes détectées et photos ;
- **une passerelle d'ampoules** : allumer, éteindre, changer la couleur ;
- des **alertes**, une **programmation**, un **scénario** et des **favoris** déjà prêts.

### Toucher les cartes virtuelles

La page de l'espace montre une **fiche** par carte, avec le temps restant en haut. Chaque fiche montre ce que la vraie carte afficherait : son état, les réglages reçus, ses ampoules, ses mesures et les **ordres reçus** de Kiwibi.

Vous pouvez la toucher comme une vraie :

- **Faire arriver** un événement (une personne devant la caméra, par exemple, avec sa photo) ;
- changer une **mesure** ;
- **Débrancher** puis **Rebrancher** la carte : Kiwibi la voit disparaître sans prévenir ;
- **Redémarrer** ;
- **Faire planter** : elle revient en annonçant un plantage.

Puis regardez ce que Kiwibi en dit : accueil, alertes, Pourquoi hors ligne ?, état du parc…

### Ouvrir Kiwibi

**Ouvrir Kiwibi** ouvre votre espace dans Kiwibi, sans mot de passe. Tout y est réel : accueil, mesures, commandes, alertes et automatismes. Une commande envoyée depuis Kiwibi arrive aussitôt à la carte virtuelle.

Un bandeau rappelle **Espace d'essai** et la date d'effacement, avec **Effacer maintenant**. Dans un espace d'essai, certaines fonctions sont fermées parce qu'elles feraient sortir quelque chose du bac à sable : écrans muraux, intégrations, rubriques **Notifications** et **Applications et IA** de « Mon compte », ajout d'utilisateurs, demandes au support, accès d'assistance. Aucun e-mail n'en part. Kiwa peut y répondre à un nombre limité de questions par espace, si le service l'a permis.

### « Ma carte », pour les développeurs

Chaque espace a un cinquième appareil, **Ma carte**, sans carte virtuelle : il attend **votre** programme, une vraie carte ou un exemple du [SDK de Kiwibi](https://github.com/Stan92/kiwibi-esp-idf/wiki) (C++ pour ESP32, Python, .NET, MicroPython).

La partie **Ma carte** de la page de l'espace donne :

- le **code de connexion**, à donner tel quel au SDK (il contient l'adresse du serveur, l'identifiant et la clé) ;
- l'**identifiant et la clé séparés**, si votre programme les demande ainsi ;
- un lien vers **le SDK et ses exemples** ;
- un **journal en direct** de chaque message qui passe : la description que la carte donne d'elle-même (ses mesures, événements et ordres), son état, ses mesures, ses événements, les ordres de Kiwibi et les réponses de la carte. Un message illisible (chiffré avec une autre clé, ou pas chiffré) ou refusé par Kiwibi y est signalé, avec la raison.

## Le compte de démonstration

Le compte de démonstration est un compte Kiwibi tout rempli, avec ses lieux, ses cartes virtuelles, ses règles, une programmation, un scénario et des favoris. Il sert à **présenter** Kiwibi.

- On y entre par une **invitation**, envoyée par la personne qui le présente.
- Un bandeau rappelle **Compte de démonstration · Remis à zéro chaque nuit**.
- Chaque nuit (4 h, heure de Paris), tout ce qui a été changé revient à l'état de départ. Les personnes invitées sont retirées à ce moment-là.

## Ensuite

- Premiers pas, quand vous aurez une vraie carte
- [Le SDK de Kiwibi](https://github.com/Stan92/kiwibi-esp-idf/wiki)
