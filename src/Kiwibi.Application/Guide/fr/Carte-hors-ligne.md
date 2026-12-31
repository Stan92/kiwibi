# Pourquoi ma carte est hors ligne ?

Quand un appareil est **hors ligne**, sa fiche commence par l'encadré **Pourquoi hors ligne ?**. Kiwibi y dit ce qu'il sait de la coupure, la cause la plus probable, et quoi faire. La liste des **Appareils** affiche aussi cette cause sous « Hors ligne ».

## Ce que Kiwibi regarde

Kiwibi croise deux sources :

- **Ce que voit le serveur** : les tentatives de connexion refusées (une clé que Kiwibi ne connaît pas), le dernier message reçu, les ordres « Éteindre » ou « Redémarrer » envoyés juste avant, la dernière batterie et le dernier signal Wi-Fi annoncés, la raison du dernier redémarrage.
- **Ce que la carte a vu** (cartes à jour du SDK de Kiwibi) : en se reconnectant, la carte dit quelle erreur l'a empêchée de revenir plus tôt, et combien de fois. Le journal de l'appareil l'écrit, par exemple « Avant de revenir : Mot de passe Wi-Fi refusé (37 fois) ».

**Ce que Kiwibi sait**, en bas de l'encadré, déplie ces faits : dernier message, connexions refusées, batterie, Wi-Fi, erreur vue par la carte.

## Les causes

De la plus sûre à la moins sûre :

| Cause | Ce que cela veut dire |
|---|---|
| **Carte non reliée** | Sa clé a été retirée : elle ne peut plus se connecter. |
| **Clé refusée** | La carte essaie, mais avec une clé que Kiwibi ne connaît pas, souvent une ancienne. |
| **Jamais connectée** | Kiwibi n'a jamais reçu de message de cette carte, ni vu d'essai de connexion. |
| **Éteinte depuis Kiwibi** | Un ordre « Éteindre » lui a été envoyé juste avant qu'elle disparaisse. |
| **Pas revenue après un redémarrage** | Un ordre « Redémarrer » lui a été envoyé, et elle n'est pas revenue. |
| **Batterie sans doute vide** | Sa batterie était faible lors de sa dernière mesure. |
| **Alimentation trop faible** | Elle a redémarré récemment parce que sa tension était trop basse. |
| **Wi-Fi faible** | Son signal Wi-Fi était faible avant la coupure. |
| **Réseau Wi-Fi introuvable**, **Mot de passe Wi-Fi refusé**, **Pas d'adresse sur le réseau**, **Serveur introuvable**, **Liaison chiffrée refusée**, **Serveur injoignable** | L'erreur que la carte a vue avant sa dernière connexion : c'est peut-être revenu. |
| **Coupure sans cause connue** | La carte ne s'est plus manifestée, sans rien annoncer avant. |

La première cause trouvée est montrée ; les autres apparaissent sous **Aussi vu**.

## Que faire

L'encadré donne les conseils de la cause trouvée : vérifier l'alimentation, le Wi-Fi (un réseau en 2,4 GHz, avec le bon mot de passe), rapprocher la carte de la box, changer de câble ou de chargeur, saisir de nouveau le code de connexion dans la page web de la carte…

- Si le code de connexion a été perdu, **Changer la clé** crée un nouveau code (l'ancien cesse de marcher). Pour une carte non reliée, le bouton s'appelle **Relier une carte**. Ces boutons et ces conseils ne sont montrés qu'aux administrateurs et au super administrateur.
- **Écrire au support** ouvre une demande avec l'appareil et le sujet déjà choisis : voir Mes données et aide.

## La carte est en panne : la remplacer

Une carte neuve peut prendre la place de l'ancienne. Tout est gardé : historique, lieu, pièce, favoris, alertes et automatismes. Réservé aux administrateurs et au super administrateur.

1. Sur la fiche de l'appareil, ouvrez **Autres actions** > **Remplacer la carte**. Le même bouton est dans l'encadré « Pourquoi hors ligne ? ».
2. Lisez ce qui est gardé, puis **Continuer**. L'ancienne carte ne pourra plus se connecter.
3. Copiez le nouveau code de connexion dans la page web de la carte neuve.
4. Quand elle se connecte, Kiwibi compare les deux. Si la neuve ne sait pas tout faire, la fiche donne la liste de ce qui ne marchera plus, avec un lien vers chaque point.
5. Kiwibi propose aussi de remettre les réglages de l'ancienne carte. Rien ne part sans votre accord.

## L'état du parc

Pour voir d'un coup d'œil les cartes fragiles, même en ligne, ouvrez **Gérer** > **État du parc** dans le menu.

Sur les 7 derniers jours, une carte est :

- **À surveiller** si elle se coupe trop souvent (par exemple 5 coupures en 24 h ou 10 en 7 jours), si elle est en ligne moins de 90 % du temps, si elle a planté plusieurs fois, si son Wi-Fi est faible, ou si son programme ou son SDK est plus ancien que le plus récent connu ;
- en **Problème** si elle est hors ligne depuis trop longtemps (24 h) ou si sa batterie est faible (sous 20 %) ;
- en **Bon état** sinon.

Les seuils exacts sont écrits en haut de la page : ils sont les mêmes pour tous les comptes et réglés par l'équipe Kiwibi. Le filtre **Tous les lieux** réduit la liste à un lieu.

## Ensuite

- Premiers pas, pour relier une carte
- La fiche d'un appareil
- Les alertes, pour être prévenu d'une coupure
