# La fiche d'un appareil

Chaque appareil a sa fiche : on l'ouvre depuis la liste **Appareils**, l'accueil, la carte ou la recherche. Tout s'y trouve, rangé en onglets : plus besoin de faire défiler pour commander l'appareil.

## L'en-tête

L'en-tête reste visible quel que soit l'onglet :

- l'**état** (en ligne ou hors ligne) et le moment où l'appareil a été vu pour la dernière fois ;
- sa **pièce** s'il en a une, et son **lieu** : touchez-le pour voir où il est sur une petite carte ;
- ses **dernières mesures**, trois au plus ;
- les boutons **Automatiser** et **⋮** (autres actions).

Le modèle de la carte, son identifiant, la version de son programme et celle du SDK sont tout en bas de la page, sous **Informations techniques**.

**Modifier**, dans le menu **⋮**, change le nom, le lieu, la catégorie, la position et la case **Utilisable par l'assistant** (voir Kiwa).

**Automatiser** propose les alertes et automatismes possibles avec cet appareil (voir Créer un automatisme). Il est réservé aux administrateurs et au super administrateur.

### Autres actions

Le menu **⋮** réunit les gestes rares. Il est réservé aux administrateurs et au super administrateur, sauf **Voir sur la carte**, proposé à tous quand l'appareil ou son lieu a une position.

- **Redémarrer** et **Éteindre l'appareil** : seulement si la carte annonce savoir le faire, et grisés quand elle est hors ligne. Une fois éteinte, la carte ne se rallume pas d'ici : il faut la débrancher puis la rebrancher.
- **Changer la clé** : crée une nouvelle clé. L'ancienne cesse aussitôt de marcher ; la carte ne se reconnecte qu'après avoir reçu la nouvelle.
- **Délier la carte** : votre mot de passe est redemandé. La carte ne peut plus se connecter, mais l'appareil et son historique restent. Pour en relier une de nouveau, choisissez **Relier une carte**.
- **Mettre à la corbeille** : l'appareil disparaît et sa carte est coupée. Il peut revenir depuis la corbeille, avec ses mesures, ses événements et ses photos.

### Pourquoi hors ligne ?

Quand l'appareil n'est pas en ligne, un encadré **Pourquoi hors ligne ?** s'affiche sous l'en-tête : la cause la plus probable, et quoi faire, dans l'ordre. Le détail est dans Pourquoi ma carte est hors ligne ?.

### Surveillance d'une caméra

Sur la fiche d'une caméra, un encadré dit si elle surveille en ce moment, jusqu'à quand, et pourquoi. **Régler** choisit quand elle se met en pause : voir Mettre une caméra en pause.

## Les onglets

Un onglet n'apparaît que s'il a quelque chose à montrer : pas d'onglet **Photos** pour un thermomètre, par exemple. L'onglet ouvert est gardé dans l'adresse de la page (`?tab=measures`…), qu'on peut donc mettre en signet ou partager avec un autre membre.

### Commandes

Une carte par fonction (« Chauffage », « Lumière », « Radio »…), avec ses réglages et ses boutons. Ils viennent de ce que la carte sait faire : rien n'est écrit d'avance dans Kiwibi.

- Un réglage part dès que vous le changez. Une fine barre animée court sur le haut de la carte tant que l'appareil n'a pas répondu, puis un message bref dit si c'est fait.
- Hors ligne, les commandes sont grisées : l'appareil ne pourrait rien recevoir.
- Le bouton **⋮** d'un réglage propose, selon le cas, **Pour une durée…**, **Programmer…** et **Ajouter aux favoris** (il s'affiche alors aussi sur votre accueil).
- Un simple utilisateur voit les valeurs, sans pouvoir les changer.
- Sur un téléphone, chaque fonction se replie ; son état se lit sans l'ouvrir.

#### Pour une durée limitée

Dans le menu **⋮** d'un réglage, **Pour une durée…** l'applique pour un temps choisi, puis Kiwibi remet la valeur d'avant. Pratique pour « allume la lampe pendant une heure » ou « arrose un quart d'heure ».

1. Ouvrez le menu **⋮** du réglage, puis **Pour une durée…**.

2. Choisissez la valeur et la durée (**Pendant** : de 5 minutes à 8 heures, ou **Autre durée**, jusqu'à 24 heures).
3. Choisissez **Envoyer**.

Tant que la durée court, une ligne dit jusqu'à quand, avec **Arrêter maintenant** (la valeur d'avant revient tout de suite) et **Prolonger** (15 minutes, 30 minutes, 1 heure ou 2 heures de plus).

> Kiwibi ne remet pas l'ancienne valeur si quelqu'un a changé le réglage entre-temps. Si l'appareil est hors ligne au moment de revenir en arrière, Kiwibi réessaie pendant 10 minutes, puis vous prévient.

Ce choix n'existe que pour les réglages dont la carte dit la valeur actuelle : sans elle, Kiwibi ne saurait pas quoi remettre.

### Automatismes

Tout ce que Kiwibi fait de lui-même avec cet appareil. Le nombre à côté du nom de l'onglet dit combien il y en a.

- **À venir** : les trois prochaines fois, avec un lien vers le calendrier de cet appareil.
- **Commandes programmées** : ce qui part à une heure dite. Voir Commandes programmées.
- **Scénarios** : tous ceux où cet appareil joue un rôle, qu'il les déclenche, les retienne (« Seulement si ») ou y soit commandé. Voir Scénarios. **Nouveau scénario** en ouvre un où il est déjà choisi.

Quand son lieu est en pause, un bandeau le dit, et **À venir** disparaît.

### Mesures

Les mesures de l'appareil, avec leur courbe.

1. Choisissez la grandeur (température, humidité…) parmi les pavés.
2. Choisissez la période : **1 heure**, **24 heures**, **7 jours** ou **30 jours**.

La bande grise, derrière la température ou l'humidité, montre ce qui est **habituel** à cette heure-là chez vous. Elle apparaît après deux semaines de mesures, sur les courbes de 7 jours au plus.

Pour une **batterie** qui se vide, Kiwibi dit dans combien de temps elle sera vide, d'après la dernière décharge complète du même appareil. La suite prévue est en pointillés sur la courbe, et **Me prévenir avant** prépare la règle d'alerte. Tant qu'il n'a pas vu une décharge complète, jusqu'à 5 %, il le dit.

Sous la courbe, une phrase dit si **des mesures manquent**. Les périodes sans mesure sont rayées : touchez-les pour savoir quand, et pourquoi si Kiwibi le sait. **Voir** ouvre **Mesures gardées** : combien de mesures, ce qui manque, et le rythme de l'appareil, sur 24 heures, 7 jours ou 30 jours. Un appareil récent doit d'abord envoyer une vingtaine de mesures : avant, Kiwibi ne connaît pas son rythme et ne dit rien.

Un **pic très court** n'est pas perdu : pour chaque minute, Kiwibi garde la valeur la plus basse et la plus haute.

**Exporter** prépare un fichier à télécharger.

1. Cochez les mesures, et ajoutez d'autres appareils au besoin : dix au plus dans un fichier.
2. Choisissez la période : **7 jours**, **Mois dernier** ou **Deux dates**, sur un an au plus.
3. Choisissez le fichier : **Excel**, **Rapport PDF**, **CSV** pour un autre logiciel, ou **JSON** pour un programme.
4. Pour Excel, CSV et JSON, choisissez **Toutes les mesures** ou **Une ligne par heure** (la moyenne, la plus basse et la plus haute).
5. Touchez **Télécharger**.

Le **rapport PDF** se lit ou s'imprime. La première page donne l'essentiel : le temps passé dans les limites, les jours à regarder, ce qui manque. Chaque mesure a ensuite sa page, avec ses courbes et la liste de ses dépassements. Les limites sont les seuils de vos alertes ; sans alerte sur un seuil, le rapport montre seulement les mesures. Il a quarante mesures au plus, et dit s'il en laisse de côté. Le super administrateur peut y mettre son propre logo. Ce rapport montre les mesures reçues : ce n'est pas une attestation.

Le fichier Excel a deux feuilles : **Mesures**, et **Ce qui manque**, avec les heures de chaque trou. Au-delà d'un million de lignes, Kiwibi fait un CSV, car Excel ne pourrait pas l'ouvrir en entier. Vous pouvez aussi demander le fichier Excel à Kiwa, sauf pour les mesures confidentielles.

**Voir les valeurs** montre les mêmes chiffres en tableau. La courbe se met à jour seule.

Sous les mesures, **État** résume la santé de la carte quand elle la donne : coupures, temps en ligne, signal Wi-Fi, dernier démarrage.

### Photos

Pour une caméra : les photos reçues, les plus récentes d'abord. Touchez une photo pour l'ouvrir en grand.

- **Sélectionner** permet d'en supprimer plusieurs ; **Tout supprimer** les efface toutes. C'est définitif dans Kiwibi ; la carte garde les siennes.
- Sur une photo de **personne détectée**, le bouton **Ce n'est pas une personne** signale que l'IA de la caméra s'est trompée. **C'est bien une personne** revient sur cet avis. Ces avis se retrouvent dans l'export de vos données, pour mesurer les erreurs de la caméra.

Les photos sont effacées automatiquement après un délai réglé par l'hébergeur de Kiwibi.

### Journal

Ce qui est arrivé à l'appareil, en quatre onglets :

- **Événements** : porte ouverte, mouvement, passage en ligne ou hors ligne, commande terminée…
- **Pannes** : quand il n'a pas fonctionné, pourquoi et pendant combien de temps. C'est le journal des pannes, limité à lui.
- **Commandes envoyées** : chaque commande, qui l'a envoyée, son résultat et sa date. Une commande pour une durée porte « Pour 1 h » ; son retour en arrière, « Fin de la durée ».
- **Réglages** (administrateurs et super administrateur) : ce qui a été changé sur l'appareil dans Kiwibi, par qui (une personne, l'assistant, l'assistance de Kiwibi…) et quand. Voir aussi l'historique des réglages.

**Événements**, **Pannes** et **Commandes envoyées** se filtrent par type et par **Période**. **Tout montrer** retire les filtres.

### Alertes

Les règles d'alerte qui surveillent l'appareil : les siennes et celles de tout son lieu. **Ajouter une règle** en crée une. Voir Les alertes.

### Description

Cet onglet est réservé aux administrateurs et au super administrateur. Il n'existe que pour une carte qui décrit elle-même ses mesures, ses événements et ses commandes.

**Descriptions** : pour chaque mesure, événement ou commande, la phrase écrite par l'auteur du programme de la carte (« Texte de la carte »). Vous pouvez écrire la vôtre à la place : elle remplace celle de la carte partout dans Kiwibi. **Reprendre le texte de la carte** revient au texte d'origine. Si la carte change son texte après vous, la mention **La carte a changé son texte** l'indique.

L'assistant Kiwa lit vos textes sans autre accord. Ceux de la carte, seulement si vous cochez **Donner les textes de la carte à l'assistant** : lisez-les d'abord, car l'un d'eux pourrait contenir une consigne destinée à l'IA. Si la carte en change un, votre accord est de nouveau demandé.

**Données confidentielles** : cochez **Garder « … » pour moi** pour qu'une donnée ne soit lue ni par l'assistant ni par le bulletin par e-mail. Vous la voyez toujours dans Kiwibi. Certaines cartes en cochent d'office (la détection de personne d'une caméra, par exemple).

Choisissez **Enregistrer** pour garder vos changements.

## Sur un téléphone

La fiche garde les mêmes onglets. Chaque fonction de l'onglet **Commandes** se replie avec la flèche ; son état reste lisible à côté du titre.

## Ensuite

- Les ampoules d'une passerelle
- Les alertes
- Les commandes programmées
- Pourquoi ma carte est hors ligne ?
