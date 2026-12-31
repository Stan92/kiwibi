# Les scénarios « si… alors »

Un scénario relie deux appareils : **si** quelque chose arrive sur l'un, **alors** Kiwibi envoie une commande à un autre, ou prévient quelqu'un. Par exemple : « Si la serre dépasse 30 °C, alors allumer l'arrosage ; et après, quand elle redescend sous 27 °C, l'éteindre ».

> **Un scénario passe par Internet.** Ne lui confiez pas une sécurité (gaz, eau, chauffage sans surveillance) : si la connexion ou le serveur tombe, il ne part pas.

Les scénarios se trouvent dans **Automatismes**, onglet **Scénarios**. Le **super administrateur** et les **administrateurs** les créent et les modifient.

## Créer un scénario

1. Dans **Automatismes**, onglet **Scénarios**, choisissez **Nouveau scénario**, ou partez d'un exemple avec Trouver une idée.
2. Donnez-lui un **nom**.
3. Touchez chaque étape pour la régler. Le bouton **+**, entre deux étapes, en ajoute une : **Commander un appareil**, **Prévenir quelqu'un**, **Demander d'abord**, **Attendre** ou **Seulement si…**.

### Quand

Le déclencheur : un **appareil surveillé** et ce qui doit lui arriver. Choisissez d'abord l'appareil : Kiwibi ne propose ensuite que ce qu'il sait faire. Ce sont les mesures et événements que sa carte décrit, ou qu'il a déjà envoyés (événements des 90 derniers jours). Une sorte qu'il ne permet pas est grisée, avec la raison dessous.

- **Une mesure** passe au-dessus ou au-dessous d'un seuil ;
- **Un événement** est annoncé par la carte (porte ouverte, personne détectée…) ;
- **Un état** : une porte est ouverte, une ampoule est allumée… Proposé pour une carte qui porte des portes, des ampoules ou d'autres éléments (voir plus bas) ;
- l'appareil **passe hors ligne** depuis au moins N minutes ;
- l'appareil **revient en ligne** après une absence de plus de N minutes ;
- **le mode de la maison** change, si le lieu se sert des modes.

Le scénario part **une fois** quand cela devient vrai, puis attend que cela cesse avant de pouvoir repartir. Une minute au moins sépare deux départs.

#### Un état : porte ouverte, ampoule restée allumée

1. **État surveillé** et **Quand il vaut** : par exemple « Contact » et « Ouverte ».
2. **Surveiller** : une porte précise, ou **N'importe lequel**.
3. **Depuis au moins (minutes)** : 0 pour partir dès que la carte l'annonce, 30 pour « restée ouverte une demi-heure ».

- Si l'état est déjà vrai quand vous enregistrez, le scénario part peu après.
- Tant que la carte est hors ligne, ou qu'elle ne connaît pas l'état, rien ne part.
- Une porte ouverte puis refermée presque aussitôt peut passer inaperçue : Kiwibi ne garde que le dernier état.

### Seulement si… (facultatif)

Une condition de plus : tant qu'elle n'est pas remplie, rien ne part. Choisissez **Un moment**, **Un appareil** ou **Le mode** ; un scénario peut les réunir. **Le mode** n'apparaît que si le lieu se sert des modes de la maison.

#### Un moment

Des **jours**, et un moment de la journée ; en dehors, rien ne part.

- **Toute la journée**.
- **Certaines heures** : une plage, qui peut passer minuit. De 18:00 à 07:00, la nuit entière compte pour le jour où elle commence.
- **Quand il fait nuit** : de la tombée du jour à l'aube, toute l'année. Le lieu de l'appareil surveillé doit avoir une position sur la carte.

#### Un appareil

Ce que dit un autre appareil au moment de partir : « seulement si la fenêtre est fermée », « seulement s'il fait moins de 20 °C dehors ».

1. **Quel appareil ?** Kiwibi ne montre que ceux qui ont quelque chose à vérifier.
2. **Que vérifier ?** Une de ses mesures, ou l'état d'une porte ou d'une ampoule précise.
3. **Il faut que ce soit** : l'état attendu, ou au-dessus / au-dessous d'une valeur. **En ce moment** rappelle la valeur actuelle.

- Trois conditions de ce genre au plus. Elles doivent **toutes** être remplies.
- Si Kiwibi ne connaît pas la réponse (appareil hors ligne, mesure de plus d'une heure), rien ne part.
- **Et après** n'en dépend pas : ce qui a été allumé sera bien éteint.
- Si l'appareil vérifié est supprimé, le scénario est suspendu et son auteur prévenu.

### Alors

Une à **huit étapes**, des commandes ou des messages. Elles partent ensemble, sauf après Attendre. Un appareil hors ligne à ce moment-là ne reçoit pas la sienne plus tard.

La liste **Appareil** montre aussi les ampoules d'une passerelle, une par une. **Toutes les ampoules**, proposé à partir de deux, les commande d'un coup : celles que la passerelle annonce au moment du départ, y compris celles ajoutées depuis. Une ampoule injoignable ne bloque pas les autres : le départ est noté « non abouti » et la nomme.

#### Les lumières d'une pièce

Si un lieu a des lumières, l'étape demande d'abord **Quoi ?** : **Une pièce** ou **Un appareil**.

1. Avec **Une pièce**, touchez la pièce, ou **Toute la maison**.
2. Choisissez **Allumer** ou **Éteindre**. Kiwibi montre les lumières concernées aujourd'hui.

- Kiwibi regarde ce qui est rangé dans la pièce **au moment du départ** : une lampe rangée plus tard suivra aussi.
- **Les prises et le chauffage ne sont pas touchés.**
- Une lumière injoignable n'arrête pas les autres.
- Si la pièce est supprimée, le scénario est suspendu et son auteur prévenu. Vous pouvez y choisir une autre pièce.

#### Lancer une ambiance

Toute une ambiance en une étape, telle qu'elle est au moment du départ. Un appareil injoignable n'arrête pas les autres ; le départ le nomme.

#### Prévenir quelqu'un

Un message avec vos mots, reçu par e-mail ou en notification selon les choix de chacun.

1. **Qui ?** **Moi**, **Tout le lieu** (toutes les personnes qui y ont accès, y compris celles qui arriveront plus tard) ou **Choisir** des personnes. Seules celles qui ont accès au lieu de l'appareil surveillé sont proposées.
2. **Message** : 200 caractères au plus. **+ l'appareil** et **+ l'heure** ajoutent le nom de l'appareil et l'heure du départ ; **+ la valeur**, la mesure qui a déclenché le scénario.
3. **Ce qui sera reçu** montre le message tel qu'il arrivera.

Le message attend la fin des heures calmes de chacun.

> Une règle d'alerte prévient avec le texte de Kiwibi. Prenez un scénario pour vos propres mots, pour choisir qui prévenir, ou pour ne prévenir que la nuit.

#### Demander d'abord

Kiwibi pose une question, et **la suite ne part que si la réponse est Oui** : « Il fait chaud : je mets le ventilateur ? ».

1. **La question**, avec vos mots. **+ l'appareil** et **+ la valeur** marchent comme dans un message.
2. **À qui ?** **À moi**, ou **À toute la maison** : la première réponse compte alors pour tout le monde, et les autres voient qui a répondu.
3. **Attendre une réponse** : 5 minutes, 15 minutes ou 1 heure.

- La question arrive sur le téléphone ou par e-mail, selon les choix de chacun, et sur l'accueil. Elle ouvre une page avec deux grands boutons, qui dit aussi ce qui sera fait. Il faut être connecté pour répondre.
- **Sans réponse, rien n'est fait.**
- Au moment du Oui, **Seulement si…** est vérifié une seconde fois : s'il ne fait plus chaud, rien ne part et Kiwibi le dit.
- Pendant ses heures calmes, une personne ne reçoit pas la question. Si personne ne peut la recevoir, le scénario s'arrête là et son journal le dit.
- Une question au plus par scénario, et elle n'est pas posée de nouveau tant qu'elle attend. Si vous modifiez le scénario entre-temps, un Oui ne fait plus rien.

#### Changer le mode de la maison

La maison passe en Présent, Absent, Nuit ou Vacances. Voir Les modes de la maison.

#### Attendre

Laissez passer du temps entre deux étapes : « allumer, attendre 5 minutes, éteindre ». Choisissez une durée, ou **Autre…** pour la donner en minutes.

- **Si le déclencheur revient pendant l'attente, elle repart de zéro** : la lumière du couloir ne s'éteint pas sur une personne qui y est encore.
- Trois attentes au plus par scénario, 24 heures en tout. Une attente doit avoir une suite.
- Pendant l'attente, **En ce moment**, en haut de la page **Automatismes**, dit ce qui va se passer et quand. **Arrêter** annule la suite.
- Une attente commencée va au bout, même si vous modifiez, suspendez ou supprimez le scénario, ou mettez tout en pause.
- Si Kiwibi était arrêté à l'heure dite, la suite se fait dès son retour, et le journal note le retard.

### Et après… (facultatif, pour une mesure ou un état)

Quand le déclencheur est une mesure, **Et après** ajoute une commande ou un message pour le retour : quand la même mesure repasse un **second seuil**.

- Pour un déclencheur « au-dessus de 30 », le second seuil est « redescend sous » une valeur **plus basse**, par exemple 27. Pour « au-dessous de », il est « remonte au-dessus de » une valeur plus haute.
- Cet écart évite que l'appareil s'allume et s'éteigne sans arrêt autour d'une même valeur.
- **Et après** ne part que si le scénario s'est vraiment déclenché avant.

Quand le déclencheur est un **état**, il n'y a pas de seuil à régler : la commande part quand l'état cesse. Par exemple : « Quand la porte s'ouvre, allumer ; quand elle se referme, éteindre ». Avec **N'importe lequel**, il faut que toutes les portes soient refermées.

### Vérifier, puis enregistrer

- **En clair**, sous les étapes, relit le scénario en une phrase. **À compléter** liste ce qui manque.
- **Essayer** dit ce qui se passerait si le déclencheur arrivait maintenant : voir ci-dessous.
- L'interrupteur **Actif** / **Suspendu** l'allume ou l'éteint.
- Choisissez **Enregistrer**.

## Essayer avant d'y croire

**Essayer** ne commande aucun appareil et ne prévient personne. Il marche même avant d'enregistrer.

La réponse vient d'abord : **Tout partirait**, **Il partirait, mais pas en entier** ou **Rien ne partirait**, avec la raison. Dessous, chaque étape : la condition est-elle remplie, l'appareil est-il en ligne, qui recevrait le message et avec quel texte.

## Ce qui s'est passé

Sous le scénario, une ligne par départ : **Tout s'est bien passé**, ou ce qui a manqué. Touchez-la pour voir chaque étape.

- **Pas parti** : le déclencheur est arrivé, mais une condition ou une pause l'a retenu. Ce n'est pas une panne ; la raison est écrite. Les fois semblables d'une même heure sont regroupées.
- **Pourquoi hors ligne ?** ouvre l'aide au branchement de la carte qui n'a pas répondu.
- **Demander à Kiwa** ouvre Kiwa avec la question déjà écrite, si votre compte a une clé d'IA.

## Tout mettre en pause

Des invités, des travaux, un essai : **Tout mettre en pause**, en haut à droite de la page **Automatismes** (**Pause** sur un téléphone), arrête d'un coup les scénarios et les commandes programmées.

1. **Où ?** Un lieu, ou **Tous mes lieux**.
2. Choisissez jusqu'à quand : **Pendant une heure**, **Jusqu'au matin** ou **Jusqu'à une date…** (30 jours au plus). Une pause a toujours une fin : impossible de l'oublier.

- Un bandeau le rappelle dans **Automatismes** et sur l'accueil, avec **Reprendre maintenant**.
- **Les alertes continuent.**
- Ce qui a déjà commencé se termine : une vanne ouverte avant la pause sera refermée.
- À la reprise, les heures passées et les événements manqués ne sont pas rattrapés. Une mesure encore au-delà de son seuil fait partir son scénario.
- C'est le lieu de l'appareil surveillé qui compte pour un scénario, et celui de l'appareil commandé pour une programmation.

Pour n'arrêter qu'un scénario, choisissez plutôt **Suspendre** dans son bouton **⋮**, dans la liste. **Essayer** et la mise à la corbeille s'y trouvent aussi.

## Les garde-fous

- Au plus 20 départs par heure : au-delà, Kiwibi suspend le scénario et prévient son auteur.
- Une mesure de plus d'une heure, ou un événement de plus de cinq minutes, ne déclenche rien.
- Un scénario « hors ligne » ne peut pas commander l'appareil qui vient de disparaître.
- Si son auteur perd l'accès au lieu, le scénario est suspendu et les administrateurs du lieu sont prévenus. La raison s'affiche dans la liste : « Suspendu par Kiwibi : … ».
- Jamais d'extinction de carte, de dessin ni de liste de stations. Au plus 30 scénarios par compte.

Les messages des scénarios arrivent selon vos choix pour la catégorie **Automatismes** (voir E-mails et notifications). Un scénario supprimé va à la corbeille 30 jours.

> Kiwa peut aussi proposer un scénario à partir d'une phrase. Il le crée seulement après votre accord ; le modifier, le suspendre ou le supprimer se fait ici.

## Ensuite

- Les commandes programmées
- Les alertes
