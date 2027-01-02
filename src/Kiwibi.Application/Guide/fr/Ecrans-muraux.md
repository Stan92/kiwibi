# Les écrans muraux

Un écran mural transforme une tablette posée au mur en tableau de bord : l'heure, la météo, ce qui demande votre attention, les mesures d'un lieu, une courbe, la dernière photo d'une caméra, et même des boutons. La tablette a **son propre accès** : depuis elle, rien d'autre du compte n'est ouvert.

> Le **super administrateur** crée des écrans pour tout le compte, les **administrateurs** pour leurs lieux. 20 écrans au plus par compte.

## Créer un écran

1. Dans le menu, ouvrez **Gérer** > **Écrans muraux**, puis **Ajouter un écran mural**.
2. Donnez-lui un **nom**, par exemple « Entrée » ou « Cuisine ».
3. Composez l'écran avec des widgets (voir plus bas). Un nouvel écran commence avec **Heure** et **À voir**.
4. Réglez le **mode nuit** et les **boutons**, puis choisissez **Créer l'écran**.

### Les widgets

**Ajouter un widget** ouvre la liste :

| Widget | Ce qu'il montre |
|---|---|
| **Heure** | L'heure et la date, en grand. |
| **Météo** | Le temps du premier lieu placé sur la carte. |
| **À voir** | Les alertes en cours et les appareils hors ligne, ou « Tout va bien ». |
| **Matériel en défaut** | Seulement les appareils en panne, d'un lieu ou de tous ceux de l'écran : utile à qui entretient l'installation. |
| **Lieu** | Tous les appareils d'un lieu, ceux ajoutés plus tard compris. |
| **Appareil** | Un appareil et ses dernières mesures. |
| **Grande valeur** | Une seule mesure, lisible de loin. |
| **Courbe** | Une mesure sur les dernières 24 heures. |
| **Dernière photo** | La dernière photo d'une caméra. |
| **Bouton** | Une commande ou une ampoule, à toucher sur la tablette. |
| **Mode de la maison** | Présent, Absent, Nuit ou Vacances, à changer en passant. Toute personne devant la tablette voit alors si la maison est vide. |
| **Ambiance** | Une ambiance à lancer d'un geste, puis **Remettre comme avant** pendant 10 minutes. |

Chaque widget a une **taille** : **Petit**, **Large** ou **Toute la largeur**. Faites-les glisser par leur poignée ⠿ pour les changer de place : la tablette les montre dans cet ordre, de gauche à droite. Les boutons **Paysage** et **Portrait** montrent l'aperçu dans les deux sens ; en portrait, un widget large prend toute la largeur. Le bouton **…** d'un widget le règle ou le retire.

### Les boutons

Les widgets **Bouton** demandent d'abord **Permettre des boutons de commande**. Seul ce qui se commande d'un geste, sans avertissement, est proposé : jamais l'extinction d'une carte, un dessin, un texte ni une liste de stations. La tablette n'envoie que la commande exacte de chaque bouton.

### La caméra en direct

Le widget **Dernière photo** peut aussi montrer la caméra en direct, quand on touche la photo. C'est éteint au départ, car toute personne devant la tablette pourra regarder, sans se connecter.

1. Allumez d'abord le direct de la caméra, sur sa fiche (voir Relier une caméra IP).
2. Sur la page de l'écran, ouvrez le bouton **…** du widget, puis **Régler**.
3. Allumez **Voir en direct en touchant la photo**, puis **Valider** et **Enregistrer**.
4. Confirmez avec votre mot de passe. L'éteindre ne le demande pas.

### Le mode nuit

Pendant les heures de nuit choisies (par exemple de 22:00 à 07:00, à l'heure de la tablette), l'écran passe en thème sombre et ses couleurs s'atténuent.

## Relier une tablette

Après **Créer l'écran**, ou avec **Relier une tablette** dans la liste, Kiwibi affiche :

- un **QR code** à scanner avec la tablette ;
- un **code à taper sur la tablette**, de la forme « ABCD-EFGH » ;
- le **lien à ouvrir sur la tablette**, à copier.

Ce code ne sert qu'une fois et vaut 15 minutes. Relier une nouvelle tablette coupe celle qui était reliée avant.

### Installer l'écran sur la tablette

Installé sur l'écran d'accueil, l'écran s'ouvre en plein écran, sans barre ni bouton pour en sortir. La marche à suivre est dans la fenêtre :

**iPad ou iPhone (Safari)**

1. Ouvrez Safari à l'adresse `/wall` de votre Kiwibi (par exemple `https://app.kiwibi.com/wall`).
2. Touchez **Partager** (le carré avec une flèche, parfois derrière « ⋯ »), puis **Sur l'écran d'accueil** et **Ajouter**.
3. Ouvrez l'icône **Écran mural** qui vient d'apparaître.
4. Tapez le code de l'écran **dans cette icône, pas dans Safari** : la liaison faite dans Safari ne passe pas à l'icône.

**Android ou autre tablette (Chrome, Edge)**

1. Scannez le QR code avec l'appareil photo, ou ouvrez l'adresse `/wall` et tapez le code.
2. Dans le menu **⋮**, choisissez **Installer l'application** ou **Ajouter à l'écran d'accueil**.
3. Ouvrez l'icône **Écran mural** : elle est déjà reliée.

**Pour finir** : réglez la mise en veille de la tablette sur « Jamais ». Sur iPad, l'**Accès guidé** (Réglages → Accessibilité) garde la tablette sur l'écran mural ; sur Android, l'**épinglage d'application** (Réglages → Sécurité) fait de même.

## Sur la tablette

- L'écran se met à jour en direct.
- **Voir en direct** ouvre la caméra en plein écran pour 2 minutes. Près de la fin, **Encore 2 minutes** prolonge, jusqu'à 10 minutes d'affilée ; sans réponse, l'écran habituel revient. Rien n'est enregistré, il n'y a pas de son, et le journal de la caméra note chaque ouverture au nom de l'écran.
- **Quelqu'un est passé** s'affiche une minute sur la caméra qui vient de voir une personne. Rien ne démarre seul. Pour une caméra qui déclare cet événement confidentiel, il faut d'abord l'ouvrir dans l'onglet **Description** de sa fiche.
- Si la connexion tombe, il l'indique (« Hors connexion depuis… ») et reprend seul.
- Une tablette pas encore reliée affiche un champ **Code de l'écran** et le bouton **Relier**.
- Dans un navigateur, le bouton **Plein écran** cache les barres. Il disparaît quand l'écran est installé.

## Gérer les écrans

La liste **Écrans muraux** montre pour chaque écran ses widgets, ses boutons, son mode nuit et sa tablette (**Reliée**, vue quand). **Modifier**, **Délier** (la tablette perd son accès tout de suite) et **Supprimer** sont dans le bouton **⋮** de chaque ligne.

## Ensuite

- L'accueil et les favoris
- Intégrations
