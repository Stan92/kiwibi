# Corbeille et historique

Kiwibi garde de quoi revenir en arrière : la **corbeille** rend ce qui a été supprimé par erreur, l'**historique des réglages** dit qui a changé quoi, et le **journal des connexions** dit qui est entré.

> Ces trois pages sont réservées au **super administrateur** et aux **administrateurs** (pour leurs lieux).

## La corbeille

Supprimer un **appareil**, un **lieu**, une **règle d'alerte**, un **scénario** ou une **programmation** le met à la corbeille. Il y reste **30 jours**, puis il est effacé pour de bon.

Aussitôt après la suppression, un message propose **Annuler** pendant quelques secondes.

Ensuite, ouvrez **Gérer**, puis **Corbeille** dans le menu. Le nombre à côté dit combien d'éléments s'y trouvent.

- **Restaurer** remet l'élément à sa place. Un appareil revient avec **son historique**, et sa carte se reconnecte **sans nouvelle clé**. Son lieu revient avec lui.
- Une règle, un scénario ou une programmation dont l'appareil ou le lieu est encore à la corbeille ne peut pas revenir avant lui.
- **Effacer pour de bon** (la croix) et **Vider la corbeille** demandent votre mot de passe. Un administrateur ne vide que ce qui concerne ses lieux.
- Trois jours avant qu'un appareil soit effacé, le super administrateur reçoit un e-mail (catégorie **Corbeille**, voir E-mails et notifications).

Pendant qu'un appareil est à la corbeille, sa carte ne peut plus se connecter, et ses mesures, son journal et ses photos sont cachés partout.

> Ne vont **pas** à la corbeille, et sont supprimés tout de suite : les utilisateurs, les photos, la photo de profil, les écrans muraux, les webhooks et le compte entier.

## L'historique des réglages

La page **Historique** liste chaque changement de réglage du compte : qui, quand, et l'**ancienne → nouvelle** valeur.

- Sujets suivis : compte, lieux, appareils, membres, règles d'alerte, scénarios, programmations, webhooks, écrans muraux, clés d'IA, accès d'assistance.
- Le filtre **Sujet** et la **période** réduisent la liste ; **Tout montrer** les retire.
- L'auteur peut être une personne, Kiwa (« via Kiwa », quand vous avez accepté une proposition), l'équipe Kiwibi pendant un accès d'assistance, ou Kiwibi lui-même.
- Un secret ou une clé n'apparaît jamais : seulement « • ».
- Un administrateur ne voit que ce qui touche ses lieux ; jamais le compte, les clés d'IA ni l'assistance.
- L'historique est gardé **12 mois**.

La fiche d'un appareil a aussi son propre historique : rubrique **Journal**, onglet **Réglages**.

Vos réglages personnels (notifications, heures calmes, langue…) ne sont pas notés : ils ne regardent que vous.

## Le journal des connexions

La page **Connexions** liste les connexions au compte : date, personne, résultat (**Réussie**, **Mauvais mot de passe**, **Mauvais second code**…), adresse IP, navigateur et lieu approximatif. Le lieu est estimé d'après l'adresse IP : il peut être loin du lieu réel.

- La recherche trouve un nom ou une adresse e-mail ; le filtre **Résultat** sépare les connexions réussies des refusées.
- Un administrateur voit les connexions des personnes qui partagent un de ses lieux.
- Le journal est gardé **12 mois**.

Chacun voit aussi ses navigateurs ouverts dans **Mon compte**, et reçoit un e-mail quand il se connecte depuis un navigateur et un pays jamais vus ensemble.

## Ensuite

- Utilisateurs et rôles
- Mes données et aide
