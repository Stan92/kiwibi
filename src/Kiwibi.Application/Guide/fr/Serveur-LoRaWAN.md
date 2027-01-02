# Relier un serveur LoRaWAN

Les capteurs **LoRaWAN** parlent de loin, à une antenne reliée à un serveur : ChirpStack, Actility ThingPark ou The Things Stack. Kiwibi se relie à ce serveur, **une seule fois**. Ses capteurs entrent ensuite tout seuls, l'un après l'autre.

Votre serveur, votre antenne et vos capteurs ne changent pas.

> La page **Aide** de Kiwibi a le même guide, **Capteurs LoRaWAN**, pas à pas et avec une courte vidéo.

## Ce qu'il faut

- Un serveur LoRaWAN déjà en marche, avec ses capteurs : **ChirpStack 4**, **Actility ThingPark X** ou **The Things Stack 3**.
- Dans ce serveur, le **décodeur** de vos capteurs (parfois nommé « codec » ou « payload formatter »). Sans lui, ils n'envoient que des données brutes, que Kiwibi ne sait pas lire.
- Être administrateur, et que votre Kiwibi reçoive par HTTPS. Le choix **Un serveur LoRaWAN** n'apparaît que dans ce cas.

## 1. Le relier

1. Dans **Appareils**, choisissez **Ajouter**, puis **Un serveur LoRaWAN**.
2. Donnez-lui un nom et un lieu, puis **Continuer**.
3. Choisissez votre serveur en haut de la fenêtre : Kiwibi montre les étapes, et ce qu'il faut recopier.
4. Le premier envoi part quand un de vos capteurs envoie une mesure. Inutile d'attendre devant l'écran.

> Le mot de passe n'est montré qu'une fois. Perdu, il se remplace sur la fiche du serveur : **Autres actions**, puis **Changer le mot de passe**. Tous ses capteurs sont coupés jusqu'à ce que vous y recopiiez le nouveau.

**Avec Actility, activez « Strict Mode ».** Sans lui, ce qui est envoyé pendant une coupure est perdu.

## 2. Ses capteurs arrivent seuls

Chaque capteur apparaît dans **À qualifier** à son premier message, avec le nom qu'il porte dans votre serveur et son numéro (DevEUI).

1. Choisissez **Qualifier**, et dites ce que veut dire chaque valeur, comme pour un capteur du commerce.
2. Plusieurs du même modèle ? **Qualifier les 12 ensemble** : une seule fois suffit pour tous (comment faire).

### Les suivants, tout seuls

Une fois un capteur qualifié, les prochains du même modèle s'acceptent d'un geste. Vous pouvez aussi les laisser entrer seuls : sur la fiche du serveur, **Autres actions**, puis **Nouveaux capteurs**.

- Ils doivent venir du même serveur, porter le même modèle et envoyer les mêmes valeurs. Au moindre écart, le capteur attend votre accord.
- Vous êtes prévenu de chaque ajout.
- Il faut que votre serveur annonce le modèle : ChirpStack donne le nom du « device profile », Actility et The Things Stack la marque et le modèle quand ils les connaissent.

Un capteur ne vous intéresse pas ? **Autres actions**, puis **Ignorer ce capteur**. Si vous le supprimez, il revient à son prochain message.

Un serveur peut amener 500 capteurs au plus.

## L'heure des mesures

Kiwibi range chaque mesure à l'heure donnée par votre serveur. Après une coupure, les mesures envoyées en retard retrouvent donc leur place sur la courbe, jusqu'à 30 jours en arrière.

## Ce que Kiwibi ne fait pas

- **Commander** un appareil LoRaWAN : il reçoit seulement ses mesures.
- **Lire des données brutes**, sans décodeur.

## Si rien n'arrive

- **Le format** : JSON, pas Protobuf.
- **L'en-tête** : son nom est `Authorization`, et sa valeur commence par `Basic`. Recopiez-la en entier.
- **Vos capteurs parlent-ils ?** Beaucoup n'envoient qu'une fois par heure. Regardez leur dernier message dans votre serveur.
- **Un seul capteur manque** : vérifiez qu'il n'est pas **Ignoré** dans **À qualifier**.

## Ensuite

- Ajouter un capteur du commerce
- La fiche d'un appareil
- Les alertes
