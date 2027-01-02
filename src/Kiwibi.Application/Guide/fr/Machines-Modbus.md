# Relier une machine Modbus

Chambre froide, pompe, compteur, onduleur : beaucoup de machines parlent **Modbus**. Un petit ordinateur placé à côté, le **boîtier**, lit leurs valeurs et les envoie à Kiwibi.

```mermaid
flowchart LR
  machine["La machine"] -- "RS485 ou réseau local" --> box["Le boîtier<br/>(chez vous)"]
  box -- "liaison chiffrée" --> kiwibi["Kiwibi"]
```

**Au départ, Kiwibi ne fait que lire la machine** : il ne peut rien y dérégler. Vous pouvez ensuite permettre de la commander, réglage par réglage. Aucun port n'est à ouvrir sur votre box.

Il faut être administrateur.

## Ce qu'il vous faut

- Un petit ordinateur toujours allumé, avec Docker : un Raspberry Pi 64 bits, par exemple.
- Un adaptateur USB vers RS485, sauf si la machine est déjà sur votre réseau.
- La machine et, si possible, sa notice.

> Dans une armoire électrique, le branchement est l'affaire d'un électricien. Coupez toujours le courant de la machine avant de toucher à ses fils.

## 1. Installer le boîtier

Ouvrez **Aide**, puis **Machine Modbus** : une courte vidéo montre les étapes. Le guide donne les commandes à copier une par une, du branchement de l'adaptateur à la mise en route. Le boîtier apparaît alors dans **Appareils**, en ligne.

Un seul boîtier lit plusieurs machines.

## 2. Ajouter la machine

Dans **Appareils**, choisissez **Ajouter**, puis **Machine Modbus**.

1. Dites quel boîtier est branché à la machine, et comment la joindre : **Adaptateur RS485** ou **Réseau local**.
2. Son adresse et sa vitesse sont écrites dans sa notice. Sinon, **Chercher son adresse et sa vitesse** les essaie à votre place.
3. Cherchez son modèle dans la bibliothèque. S'il y est, ses valeurs sont déjà prêtes.

## 3. Trouver ses valeurs sans la bibliothèque

Touchez **Elle n'est pas dans la liste**. Deux chemins, qui peuvent se mélanger :

- **Explorer la machine** : Kiwibi relit ses cases sans arrêt et montre celles qui bougent. Posez la main sur le capteur, ouvrez la porte, allumez la pompe : la bonne valeur monte en tête.
- **J'ai la notice** : tapez le numéro d'une valeur. Kiwibi montre les lectures possibles ; choisissez celle qui ressemble à la réalité.

Une fois enregistrée, la machine est un appareil comme un autre : courbes, alertes, scénarios et Kiwa.

## Commander la machine

Changer la température voulue d'une chambre froide, arrêter une pompe : Kiwibi peut aussi écrire dans la machine, si vous le permettez.

> **Un mauvais ordre peut abîmer une machine, ou blesser.** Kiwibi n'est pas une sécurité : l'arrêt d'urgence et les protections restent dans la machine.

Trois accords sont nécessaires :

1. **Le boîtier**, sur place : ajoutez la ligne `MACHINE_WRITES=true` à son fichier `.env`, puis relancez-le avec `docker compose up -d`. Kiwibi ne peut pas le faire à votre place, c'est voulu.
2. **Cette machine**, dans Kiwibi : sur sa fiche, ouvrez **Autres actions**, puis **La commander**, et donnez votre mot de passe.
3. **Chaque commande**, une par une : son nom, le numéro écrit dans la notice, et ses **limites**. Personne ne pourra les dépasser, et le boîtier les revérifie.

Les commandes sont ensuite sur la fiche de la machine. **Fait** veut dire que le boîtier a relu la machine, et qu'elle a bien gardé la valeur.

Les automatismes et Kiwa n'y ont pas droit au départ : cochez-les commande par commande. Un automatisme change un même réglage une fois par minute au plus, et Kiwa demande toujours votre accord.

Pour tout arrêter : **Ne plus commander**, sur la même page.

## Pendant une coupure d'Internet

Le boîtier garde les mesures et les envoie au retour de la liaison, même s'il a redémarré entre-temps.

## S'exercer sans machine

Trois machines simulées, une chambre froide, un compteur et une pompe, se lancent avec Docker : [mode d'emploi](https://github.com/Stan92/kiwibi/tree/main/deploy/modbus-demo).

## Si elle ne répond plus

Sa fiche dit ce qu'il faut vérifier, dans l'ordre : le boîtier, l'alimentation de la machine, les fils, puis l'adresse et la vitesse.

Si le boîtier est en panne, reliez-en un autre, puis ouvrez **Autres actions** et **Changer de boîtier** sur la fiche de la machine. Ses courbes et ses automatismes restent.

## Ensuite

- Fiche d'un appareil
- Alertes
