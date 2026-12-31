# Les ampoules d'une passerelle

Certaines cartes ne mesurent rien elles-mêmes : elles servent de **passerelle** vers d'autres objets. Une passerelle Zigbee, par exemple, commande des ampoules connectées. Dans Kiwibi, ces objets s'appellent des **éléments** : chaque ampoule a sa propre carte sur la fiche de la passerelle, dans l'onglet **Commandes**.

> Le nom du bloc (« Ampoules »…), le bouton d'ajout et les réglages proposés viennent de la passerelle elle-même. Cette page décrit le cas d'une passerelle d'ampoules ; une autre passerelle peut nommer les choses autrement.

## Ce que montre la carte d'une ampoule

- Un **rond** de la couleur que l'ampoule donne en ce moment, et vide si elle est éteinte.
- Son **nom**, et son état en quelques mots (« Allumée · 70 % »…).
- Un **interrupteur** pour l'allumer ou l'éteindre.
- Les réglages que la passerelle annonce pour elle :
  - **intensité**, par un curseur ;
  - **blanc** (du chaud au froid), par un curseur ;
  - **couleur** : une pastille ouvre une petite fenêtre avec six teintes (Orange, Rouge, Jaune, Vert, Bleu, Violet), ou **Ou une autre** pour en choisir une librement. Elle se ferme d'un clic à côté ou avec Échap.

Blanc et couleur ne s'additionnent pas : le réglage que vous touchez fait passer l'ampoule dans ce mode. L'autre reste utilisable, mais grisé.

Les cartes des ampoules se rangent côte à côte, trois au plus par ligne sur grand écran.

## Toutes d'un coup

À côté du titre, **Tout allumer** et **Tout éteindre** commandent toutes les ampoules de la passerelle. Une ampoule injoignable est laissée de côté. Un seul message annonce la fin ; il nomme celles pour qui cela n'a pas marché.

## « à confirmer »

Une ampoule Zigbee met quelques secondes à confirmer un ordre. Pour ne pas vous faire attendre, Kiwibi montre aussitôt le nouvel état, suivi de **· à confirmer**. La mention disparaît dès que l'ampoule a répondu. Si elle refuse ou ne répond pas, l'écran revient à l'état d'avant.

## Une ampoule injoignable

Si la passerelle n'arrive plus à joindre une ampoule (coupée à l'interrupteur, ou trop loin), sa carte porte **Injoignable** et montre son dernier état connu. Ses curseurs et sa couleur ne sont plus proposés tant qu'elle ne revient pas.

## Ajouter, renommer, retirer une ampoule

- Le bouton d'ajout est à côté du titre du bloc, par exemple **Ajouter une ampoule**. Une fenêtre demande confirmation, avec les explications de la passerelle (souvent : mettre l'ampoule en mode appairage). La nouvelle ampoule apparaît quand la passerelle l'a trouvée.
- Le menu **⋮** d'une ampoule propose, selon ce que la passerelle sait faire, **Renommer** et la retirer. Le nom est gardé par la passerelle, qui limite sa longueur : un nom avec des accents peut revenir un peu plus court.

Ces boutons sont réservés aux administrateurs et au super administrateur. Un simple utilisateur voit l'état des ampoules sans pouvoir les commander.

## Remplacer une ampoule

Une ampoule a grillé ? La neuve peut reprendre sa place partout, sans rien refaire.

1. Ajoutez d'abord l'ampoule neuve à la passerelle.
2. Dans le menu **⋮** de l'ancienne, choisissez **Remplacer…**.
3. Choisissez celle qui prend sa place. Une ampoule dont rien ne se sert encore est proposée d'abord. **Faire changer 3 secondes, pour vérifier** l'allume ou l'éteint, puis la remet comme avant.
4. La fenêtre dit **ce qui suivra** : sa pièce, ses ambiances, automatismes, commandes programmées, alertes, favoris, écrans muraux et accès de passage. Si la neuve ne sait pas tout faire (la couleur, par exemple), c'est écrit avant.
5. Touchez **Remplacer**.

La neuve reprend aussi le nom de l'ancienne, si la passerelle sait renommer. L'ancienne reste dans la liste tant que la passerelle l'annonce : retirez-la ensuite par son menu. Le journal garde ce qui s'est passé avec elle.

## Favoris et durée limitée

- Dans le menu **⋮** d'une ampoule, **Ajouter aux favoris** la met sur votre accueil, avec son interrupteur.
- Dans le même menu, **Pour une durée…** l'allume (ou change sa couleur) pour un temps choisi, puis Kiwibi remet l'état d'avant. Voir la fiche d'un appareil.

## Commander les ampoules automatiquement

- À une heure donnée : une commande programmée, pour une ampoule ou pour **Toutes les ampoules**.
- Quand quelque chose arrive : un scénario. Une ampoule peut aussi en être le déclencheur, par exemple « restée allumée 30 minutes ».

## L'assistant et les ampoules

Par défaut, l'état des ampoules est **confidentiel** : l'assistant Kiwa connaît leurs noms, pas leur état. Pour le lui ouvrir, décochez la donnée dans l'onglet **Description** de la passerelle.

## Ensuite

- La fiche d'un appareil
- Kiwa, l'assistant
