# Les alertes

Une **règle d'alerte** dit à Kiwibi quand vous prévenir : une carte qui ne répond plus, une température trop haute, une porte qui s'ouvre… Quand la règle se déclenche, une **alerte** s'ouvre. Elle se voit dans la page **Alertes**, et part par e-mail ou en notification à ceux qui l'ont choisi.

> Seuls le **super administrateur** et les **administrateurs** créent et modifient les règles. Un simple utilisateur voit les règles et les alertes de ses lieux.

## Les huit sortes de règles

| De quoi voulez-vous être prévenu ? | Ce qui ouvre l'alerte |
|---|---|
| **Une mesure dépasse une valeur** | Une mesure passe **au-dessus** ou **au-dessous** d'un seuil, pendant plus de N minutes (10 par défaut) ou **même un instant** : Kiwibi prévient alors aussi d'une pointe déjà passée. |
| **Une mesure change vite** | Une mesure **monte** ou **baisse** de tant en un temps donné, de 15 minutes à 24 heures. |
| **Quelque chose arrive** | La carte annonce un événement : porte ouverte, personne détectée… |
| **Quelque chose dure trop** | Une porte reste ouverte, une ampoule reste allumée… pendant plus de N minutes. |
| **Un appareil ne répond plus** | La carte ne s'est plus manifestée depuis plus de N minutes (10 par défaut). |
| **Un appareil revient** | La carte revient après une absence de plus de N minutes (0 : à chaque retour). Une toute première connexion prévient toujours. |
| **Une batterie sera bientôt vide** | La batterie d'un appareil sera vide dans moins de 2, 6 ou 24 heures. |
| **Aucun signe** | Rien ne bouge dans un lieu pendant plusieurs heures : ni mouvement, ni porte. |

Les mesures et les événements proposés sont ceux que vos cartes annoncent.

## Créer une règle

1. Ouvrez **Alertes** dans le menu.
2. Dans la carte **Règles**, choisissez **Ajouter une règle**. Pour partir d'un exemple (« Le congélateur se réchauffe », « Risque de gel »…), choisissez plutôt Trouver une idée.
3. Choisissez le **lieu surveillé** puis, sous **Quels appareils ?**, **Tout le lieu**, **Une pièce** ou **Un appareil**.
4. Touchez la sorte de règle sous **De quoi voulez-vous être prévenu ?**, puis remplissez ce qu'elle demande : mesure, seuil, minutes, événement ou état. Seul est proposé ce que les appareils choisis décrivent ou ont déjà envoyé. Une carte qui n'a encore rien envoyé ne permet donc qu'une règle « hors ligne » ou « retour en ligne ».
5. Si le lieu se sert des modes de la maison, **Seulement quand la maison est en** limite la règle à certains modes.
6. Donnez un **nom** à la règle, par exemple « Cave trop humide ». Il est facultatif : sans lui, Kiwibi en écrit un.
7. Relisez **En clair**, puis choisissez **Ajouter**.

Si vous n'avez encore aucune règle, la page propose des exemples tout prêts : un clic ouvre la fenêtre déjà remplie.

### Une mesure qui change vite

« Le congélateur prend 3 °C en une heure » prévient plus tôt qu'un seuil, et marche sans connaître la bonne température.

Choisissez la mesure, **Monte** ou **Baisse**, **De combien** et **En combien de temps**. Kiwibi relit les sept derniers jours : la plus grande variation habituelle, et combien de fois la règle aurait prévenu. Avec moins d'un jour de mesures, il dit qu'il ne peut pas encore répondre.

L'alerte se termine quand la mesure ne monte (ou ne baisse) plus aussi vite ; cela ne veut pas dire qu'elle est revenue à la normale.

### Une batterie bientôt vide

Kiwibi retient comment la batterie de chaque appareil s'est vidée la dernière fois, et s'en sert pour dire quand elle le sera de nouveau. Choisissez d'être prévenu **2 heures**, **6 heures** ou **24 heures avant**.

- Il faut que Kiwibi ait vu cette batterie se vider une fois entièrement, jusqu'à 5 %. Avant, il ne peut pas prévenir : gardez une règle **Une mesure dépasse une valeur**, batterie au-dessous de 20 % par exemple.
- C'est une estimation : elle change avec l'usage.
- L'alerte se termine quand la batterie est rechargée.
- Un capteur à pile met des mois à se vider : Kiwibi ne sait pas en prévoir la fin. Pour lui aussi, préférez un seuil.

### « Aucun signe » : veiller sur un proche

Une personne âgée vit seule, et d'habitude elle passe devant le détecteur ou ouvre une porte chaque matin. Cette règle vous prévient si rien ne bouge pendant une durée que vous choisissez, de 1 à 24 heures. Il faut un détecteur de mouvement ou de porte chez cette personne.

1. Dans **Trouver une idée**, choisissez **Veiller sur un proche** : la fenêtre s'ouvre déjà remplie.
2. Vérifiez **Ce qui compte comme un signe** : les portes et les détecteurs du lieu. Un seul signe, où que ce soit, suffit à rassurer.
3. Choisissez la durée, puis les heures surveillées, par exemple de 08:00 à 22:00. Le décompte repart au début de ces heures : une nuit calme ne prévient personne.
4. Après trois jours de signes, Kiwibi dit combien de fois la règle vous aurait prévenu.
5. Cochez **La personne qui vit ici est au courant et d'accord**. Sans cela, la règle ne s'enregistre pas.

Si tous les détecteurs se taisent, Kiwibi ne sait plus si quelqu'un bouge : il vous le dit par un message différent.

Quand le logement est vide, le menu **⋮** de la règle propose **Personne à la maison** : choisissez le retour prévu, la surveillance reprend toute seule.

> Ce n'est pas une téléassistance. Une coupure d'Internet, une pile vide ou un téléphone muet peuvent empêcher un message de partir ou d'arriver.

### Une alerte urgente

Cochez **Alerte urgente** pour ce qui ne peut pas attendre le matin : elle prévient même pendant les heures calmes de chacun, sauf ceux qui l'ont refusé.

> Un téléphone en « Ne pas déranger » peut rester muet, et Kiwibi n'est pas une alarme de sécurité.

### Un lieu, une pièce ou un seul appareil

Avec **Tout le lieu**, la règle vaut pour **tous les appareils du lieu**, ceux ajoutés plus tard compris.

Avec **Une pièce**, elle vaut pour ce qui est rangé dans cette pièce, y compris ce qui y sera rangé plus tard. Pour une porte ou une ampoule, c'est sa propre pièce qui compte, pas celle de sa carte. Un appareil retiré de la pièce n'est plus surveillé par cette règle. Si la pièce est supprimée, la règle est suspendue et les administrateurs du lieu sont prévenus.

Pour n'en surveiller qu'un, choisissez **Un appareil**, ou créez la règle depuis sa fiche, rubrique **Alertes** : voir La fiche d'un appareil. Cette rubrique montre aussi les règles de son lieu et de sa pièce.

### Suspendre, modifier, supprimer

Touchez une règle pour la modifier. Son bouton **⋮** propose aussi **Suspendre** ou **Reprendre**, et **Mettre à la corbeille**. Suspendre ou modifier une règle ferme ses alertes en cours. Une règle mise à la corbeille se restaure pendant 30 jours (voir Corbeille et historique).

## Alerte en cours, alerte terminée

- Une règle ouvre **une seule alerte par appareil** à la fois.
- L'alerte s'ouvre quand le problème a duré assez longtemps, et **se termine d'elle-même** quand il cesse : la carte revient, la mesure repasse du bon côté du seuil.
- Pour un événement ou un retour en ligne, l'alerte reste ouverte un quart d'heure : les répétitions de ce quart d'heure ne vous préviennent pas de nouveau.
- Hors ligne, la dernière mesure d'une carte ne compte plus. Un appareil jamais connecté n'est pas « en panne ».

### Une coupure d'Internet ou de courant

Si au moins trois appareils d'un même lieu se taisent en même temps, vous recevez **un seul message**, puis un seul quand ils sont revenus. La liste n'a qu'une ligne ; **Voir les … appareils** les nomme. Au retour, Kiwibi dit si c'était sans doute le courant ou Internet, quand les cartes permettent de le savoir.

Après une coupure, une carte envoie les mesures qu'elle avait gardées. Kiwibi les relit, et un seul message dit ce qui s'est passé entre-temps, avec les vraies heures. Les automatismes, eux, ne réagissent jamais à une mesure en retard.

Pour voir si d'autres appareils se taisent aussi, « ne répond plus » n'est jamais annoncé avant un peu plus de 3 minutes de silence, sauf par une règle urgente.

### Retrouver ses alertes

En haut de la page, **En cours** montre les alertes ouvertes ; **Toutes** montre aussi celles qui sont terminées, avec leurs dates. Le nombre d'alertes en cours s'affiche aussi à côté de **Alertes** dans le menu.

## Qui est prévenu ?

Une règle prévient **toutes les personnes qui ont accès au lieu**. Chacune choisit, dans **Mon compte**, rubrique **Notifications**, de recevoir les alertes par e-mail, sur son téléphone, ou pas du tout : voir E-mails et notifications.

## Les heures calmes

Chacun peut régler ses **heures calmes**, par exemple de 22:00 à 07:00 (**Mon compte**, rubrique **Notifications**, carte **Heures calmes**). Pendant ces heures, les e-mails et les notifications attendent.

À la fin des heures calmes, s'il y a plusieurs envois en attente, vous recevez **un seul résumé**, par e-mail ou en notification selon vos choix :

- **Toujours en cours** : les alertes encore ouvertes ;
- **Terminé pendant vos heures calmes** : ce qui s'est arrangé seul, par exemple une absence et son retour sur une même ligne ;
- **Messages de Kiwibi** : par exemple ceux des scénarios et des commandes programmées.

Les règles **urgentes** préviennent quand même : la carte en donne la liste. Pour ne pas les recevoir la nuit, décochez **Recevoir les alertes urgentes pendant ces heures** ; ce choix ne vaut que pour vous.

Un seul envoi en attente part tel quel. Sans heures calmes, vous êtes prévenu à toute heure. Le bouton **Aucune** les retire.

## Ensuite

- E-mails et notifications
- Les scénarios « si… alors », pour agir en plus de prévenir
- Pourquoi ma carte est hors ligne ?
