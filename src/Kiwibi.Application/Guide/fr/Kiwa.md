# Kiwa, l'assistant

**Kiwa** répond en langage courant à vos questions sur votre compte : vos lieux, vos appareils, leurs mesures, ce qui leur est arrivé, vos alertes et vos automatismes. Il peut aussi préparer une commande ou une règle d'alerte, que vous acceptez ou non, vous faire un fichier Excel, ou vous écrire un e-mail.

Kiwa n'existe que si le compte a une clé d'IA : voir La clé d'IA du compte, plus bas.

## Ouvrir le volet

Choisissez la bulle **Assistant** dans la barre du haut. Le volet s'ouvre à droite, quelle que soit la page : vous pouvez vérifier sa réponse sans le fermer.

La première fois, Kiwa explique ce qu'il envoie au service d'IA. Lisez, puis choisissez **J'ai compris**.

En haut du volet :

- **+** commence une **nouvelle conversation** ;
- la liste ouvre **vos conversations**, pour en reprendre ou en supprimer une. Elles ne sont visibles que de vous.

## Poser une question

Écrivez votre question, puis Entrée ou le bouton d'envoi. Trois exemples sont proposés au départ, comme « Y a-t-il quelque chose d'anormal ? ».

Kiwa lit les données de votre compte, puis répond. Sous sa réponse, des liens **Vérifier dans Kiwibi** mènent aux pages d'où viennent ses chiffres : une courbe, un journal, une liste d'alertes…

Quelques exemples de ce qu'il sait faire :

- « Où a-t-il fait le plus froid cette semaine ? »
- « Que s'est-il passé aujourd'hui ? »
- « Combien de fois la porte s'est-elle ouverte hier ? »
- « Quel temps fera-t-il demain au chalet ? » (prévisions d'[Open-Meteo](https://open-meteo.com/))
- « Comment marche une commande programmée ? »

Il ne répond pas aux questions sans rapport avec Kiwibi et vos appareils : ce n'est pas un moteur de recherche.

### Se faire guider

« Comment ajouter un écran mural ? », « Où changer mon mot de passe ? »… Kiwa lit la bonne page de ce guide et vous donne les étapes, une par ligne. Le lien sous sa réponse ouvre la page entière.

### Parler au lieu d'écrire

Le bouton **Dicter** (le micro) remplit la question à la voix. La dictée est celle du navigateur : elle n'existe pas dans tous, demande l'accès au micro et, souvent, une connexion à Internet.

## Les propositions de Kiwa

Pour un administrateur ou le super administrateur, Kiwa peut aussi **préparer** quelque chose. Rien ne part sans votre accord, sauf si vous avez choisi d'envoyer sans qu'il vous demande : il affiche une fiche, à accepter ou non.

### Une commande

« Arrose la serre pendant un quart d'heure », « mets le volume à 40 »… Kiwa prépare une fiche **Commande proposée** : son titre (le nom de la commande et l'appareil, dans votre langue), la valeur d'avant et la nouvelle, et la durée s'il y en a une.

- **Envoyer** la fait partir. La fiche suit ensuite son résultat.
- **Ignorer** l'écarte. La fiche écartée garde « avant → après », pour voir ce qui aurait changé.

Une commande peut aussi être prévue pour plus tard : la fiche devient alors **Commande à programmer**, avec un bouton **Programmer** (voir Commandes programmées).

Kiwa ne propose jamais d'éteindre une carte, ni d'envoyer un dessin ou une liste de stations de radio.

### Une règle d'alerte

« Préviens-moi si la serre dépasse 30 °C »… La fiche **Règle d'alerte proposée** décrit la règle. **Créer la règle** la crée telle quelle ; **Modifier** ouvre la fenêtre de la règle pour la retoucher avant ; **Ignorer** l'écarte. Kiwa peut de même proposer de modifier, suspendre, reprendre ou supprimer une règle existante. Voir Les alertes.

### Une ambiance

« Quelles ambiances ai-je ? », « Lance la soirée film », « Bonne nuit tous les soirs à 23 h »… Kiwa connaît vos ambiances et prépare une fiche, qui dit ce qui changerait. **Lancer l'ambiance** la lance et montre le résultat ; **Programmer** l'inscrit à l'heure dite. Une ambiance attend toujours votre accord, même si vos commandes partent sans lui. Kiwa ne la propose pas si l'un de ses appareils n'est pas **utilisable par l'assistant**, et n'en crée pas.

### Un automatisme

Kiwa sait aussi préparer un scénario « si… alors », qui commande un appareil, prévient quelqu'un avec vos mots, ou les deux, et une commande programmée :

- « Préviens-moi la nuit si la porte s'ouvre » ;
- « Allume le salon une demi-heure avant le coucher du soleil » ;
- « Allume le couloir 5 minutes quand quelqu'un passe la nuit » ;
- « Allume le ventilateur au-dessus de 27 °C, seulement si la fenêtre est fermée » ;
- « Éteins les lumières de la chambre tous les soirs à 23 h ».

Il connaît vos pièces par leur nom, aussi pour une règle d'alerte. Il ne propose pas une pièce si l'une de ses lumières n'est pas **utilisable par l'assistant**. Pour allumer ou éteindre une pièce tout de suite, passez par l'accueil.

Demandez-lui aussi pourquoi un scénario n'a pas marché : « Pourquoi la lampe ne s'est-elle pas allumée hier soir ? ». Il lit ce qui s'est passé et dit quoi changer ; il ne modifie pas le scénario lui-même.

Vous pouvez écrire ces phrases dans le volet, ou dans le champ **Dites ce que vous voulez** de la fenêtre Trouver une idée.

### Envoyer sans me demander

Pour gagner du temps, un administrateur peut laisser partir sans accord les commandes qu'il demande à Kiwa.

1. Ouvrez **Mon compte**, onglet **Applications et IA**.
2. Dans la carte **Assistant**, cochez **Envoyer sans me demander les commandes que je demande à l'assistant**.
3. Choisissez **Enregistrer**.

La fiche s'affiche alors comme **Commande envoyée automatiquement**. Cela ne vaut que :

- pour une commande à envoyer tout de suite, à un appareil en ligne et **utilisable par l'assistant** ;
- jamais pour une commande qui demande confirmation ;
- jamais pour les règles, les programmations ni les scénarios, qui attendent toujours votre accord.

Le super administrateur peut l'interdire pour tout le compte : case **Permettre l'envoi sans accord**, dans la carte **Intelligence artificielle**.

Quand ce choix est actif (et permis dans le compte), l'accueil de Kiwa ne dit plus qu'il ne fait rien de lui-même : il prévient qu'il peut envoyer une commande sans attendre votre accord, comme vous l'avez choisi dans « Mon compte ».

## Un fichier Excel

« Fais-moi un fichier Excel de la semaine »… Kiwa remplit un classeur avec ce que vous pouvez voir dans Kiwibi : une feuille par liste demandée (événements, appareils, mesures…). Les lignes viennent directement de Kiwibi, avec vos droits : Kiwa ne les écrit pas lui-même.

Choisissez **Télécharger**. Le fichier n'est téléchargeable que par vous, et il est effacé après un jour : passé ce délai, redemandez-le.

## Un e-mail, à votre seule adresse

« Envoie-moi ce résumé par e-mail »… Kiwa peut vous écrire, avec le fichier Excel joint si vous le demandez. Il n'écrit **qu'à votre propre adresse** : il n'y a pas de destinataire à choisir.

## Écrire au créateur de Kiwibi

Kiwa sait aussi d'où il vient : demandez-lui qui l'a créé, ou son âge.

Si le Kiwibi que vous utilisez le permet, vous pouvez écrire à son créateur : « Écris à ton créateur que j'aimerais une version pour les bateaux ». Kiwa prépare une fiche **Message** : relisez, puis choisissez **Envoyer** ou **Ignorer**. Rien ne part sans ce bouton.

Votre nom et votre adresse e-mail sont joints au message, pour que la réponse vous arrive directement. Trois messages par jour au plus ; aucun depuis le bac à sable ni un compte de démonstration.

Pour un problème avec votre compte ou vos cartes, préférez une demande d'aide.

## Les dessins

Pour une carte qui affiche des dessins (un écran, par exemple), la fenêtre du dessin propose **Décrire un dessin** : écrivez ou dictez « un chat endormi sur un livre », puis **Dessiner**. Kiwa compose le dessin ; **Retoucher** le modifie (« ajoute deux étoiles »), **Revenir au dessin d'avant** annule la retouche. Le dessin ne part vers la carte que quand vous l'envoyez vous-même.

## Tutoiement ou vouvoiement

Dans **Mon compte**, onglet **Applications et IA**, carte **Assistant** : **En vous vouvoyant** ou **En vous tutoyant**. Ce choix ne vaut que pour vous, et n'est proposé que si Kiwibi est en français. Kiwa répond dans la langue de Kiwibi que vous avez choisie.

## La clé d'IA du compte

Kiwa passe par un service d'IA : **Claude** (Anthropic) ou **OpenAI**. C'est le **super administrateur** du compte qui donne la clé, et son usage est facturé par ce service, sur le compte qu'il y a ouvert.

1. Créez une clé API chez le service (platform.claude.com ou platform.openai.com).
2. Dans Kiwibi, ouvrez **Mon compte**, onglet **Applications et IA**, carte **Intelligence artificielle**.
3. Collez la clé dans **Clé API**, puis **Enregistrer**. Votre mot de passe est redemandé.

Kiwibi vérifie la clé auprès du service, la chiffre et ne la montre plus : seuls ses quatre derniers caractères restent affichés. **Remplacer** et **Retirer** la changent ou l'oublient. Retirer une clé dans Kiwibi ne l'annule pas chez le service : supprimez-la aussi là-bas.

## Votre propre IA

Si vous ne voulez rien envoyer à Claude ni à OpenAI, Kiwa peut se servir d'un service d'IA que vous choisissez : sur un serveur à vous, ou chez un hébergeur. Il doit parler comme OpenAI, ce que font Ollama, vLLM et Mistral.

1. Dans la même carte, cliquez sur **Utiliser votre propre IA**.
2. Donnez l'**adresse du service** (elle finit souvent par `/v1`) et sa clé, s'il en demande une, puis **Chercher les modèles**.
3. Choisissez un **modèle**, tapez votre mot de passe, puis **Essayer et enregistrer**. L'essai peut durer près d'une minute ; rien de vos données n'y part.

Une fois en service, **elle est la seule à répondre**. Si elle est en panne, Kiwa le dit : vos questions ne partent jamais chez Claude ni OpenAI, même si leurs clés sont enregistrées. Le bouton **Dicter** disparaît aussi, car certains navigateurs envoient la voix à leur éditeur. Pour revenir en arrière, cliquez sur **Retirer**.

Si l'essai échoue, Kiwibi dit pourquoi :

| Message | Que faire |
|---|---|
| Le modèle a perdu le début du texte | Donnez-lui au moins 32 000 jetons de contexte. Avec Ollama : `OLLAMA_CONTEXT_LENGTH=32768`, puis relancez-le. |
| Il ne sait pas appeler d'outils | Choisissez un modèle qui le sait. Avec vLLM, lancez-le avec `--enable-auto-tool-choice` et `--tool-call-parser`. |
| Il est trop lent | Il faut une vraie carte graphique : chaque question envoie environ 20 000 jetons. |
| Le serveur ne répond pas | Il doit être joignable depuis Internet, en `https://`, sauf si Kiwibi est installé chez vous et que ce réglage est permis. |

Avec les deux clés, Kiwibi choisit le service selon le besoin, et passe à l'autre si l'un refuse. Sans clé, le bouton **Assistant** n'apparaît pas.

### Le plafond du mois

**Consommation de ce mois** donne le nombre d'appels faits au service, sur un plafond mensuel fixé par l'hébergeur de Kiwibi (2 000 par défaut). Une question demande souvent deux ou trois appels. Le plafond atteint, Kiwa s'arrête jusqu'au premier jour du mois suivant.

## Ce que Kiwa voit, et ce qu'il ne voit pas

- Kiwa ne voit que **votre compte**, et seulement les lieux qui vous sont ouverts. Un simple utilisateur peut connaître les noms et les rôles des autres membres, pas leurs adresses ni leurs connexions.
- Il envoie au service d'IA votre question, les noms de vos lieux et de vos appareils, et les valeurs qu'il lit. Il n'envoie **jamais** vos photos, vos positions, vos adresses ni vos clés. Les noms des membres du compte sont remplacés par des pseudonymes avant de partir, puis remis dans sa réponse. Pour la météo, la position du lieu est arrondie à environ un kilomètre.
- Un appareil dont la case **Utilisable par l'assistant** est décochée (fenêtre **Modifier** de l'appareil) lui est complètement caché.
- Une donnée cochée **Garder « … » pour moi** dans l'onglet **Description** de l'appareil n'est jamais lue par Kiwa. S'il en a besoin, il le dit et indique où l'ouvrir. Voir la fiche d'un appareil.
- Les textes écrits par la carte elle-même ne lui sont donnés qu'après l'accord d'un administrateur.

## Ensuite

- La recherche
- Les alertes
- Mon compte
