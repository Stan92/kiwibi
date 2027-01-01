# Relier une machine Modbus

Chambre froide, pompe, compteur, onduleur : beaucoup de machines parlent **Modbus**. Un petit ordinateur placé à côté, le **boîtier**, lit leurs valeurs et les envoie à Kiwibi.

```mermaid
flowchart LR
  machine["La machine"] -- "RS485 ou réseau local" --> box["Le boîtier<br/>(chez vous)"]
  box -- "liaison chiffrée" --> kiwibi["Kiwibi"]
```

**Kiwibi ne fait que lire la machine** : il ne peut rien y dérégler. Aucun port n'est à ouvrir sur votre box.

Il faut être administrateur.

## Ce qu'il vous faut

- Un petit ordinateur toujours allumé, avec Docker : un Raspberry Pi 64 bits, par exemple.
- Un adaptateur USB vers RS485, sauf si la machine est déjà sur votre réseau.
- La machine et, si possible, sa notice.

> Dans une armoire électrique, le branchement est l'affaire d'un électricien. Coupez toujours le courant de la machine avant de toucher à ses fils.

## 1. Installer le boîtier

Ouvrez **Aide**, puis **Une machine Modbus**. Le guide donne les commandes à copier une par une, du branchement de l'adaptateur à la mise en route. Le boîtier apparaît alors dans **Appareils**, en ligne.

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

## Si elle ne répond plus

Sa fiche dit ce qu'il faut vérifier, dans l'ordre : le boîtier, l'alimentation de la machine, les fils, puis l'adresse et la vitesse.

Si le boîtier est en panne, reliez-en un autre, puis ouvrez **Autres actions** et **Changer de boîtier** sur la fiche de la machine. Ses courbes et ses automatismes restent.

## Ensuite

- Fiche d'un appareil
- Alertes
