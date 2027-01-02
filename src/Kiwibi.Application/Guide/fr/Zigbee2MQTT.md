# Relier Zigbee2MQTT

Zigbee2MQTT est un programme libre qui fait parler ensemble des appareils Zigbee de toutes les marques. S'il tourne déjà chez vous, ses appareils entrent dans Kiwibi, et se commandent d'ici.

```mermaid
flowchart LR
  lamp["Ampoules, prises, capteurs"] -- "Zigbee" --> z2m["Zigbee2MQTT<br/>(chez vous)"]
  z2m -- "liaison chiffrée" --> kiwibi["Kiwibi"]
```

**Aucun port à ouvrir sur votre box** : c'est Zigbee2MQTT qui appelle Kiwibi.

Il faut être administrateur, et que votre Kiwibi reçoive les capteurs du commerce. Le choix **Zigbee2MQTT** n'apparaît que dans ce cas.

## 1. Créer la liaison

1. Dans **Appareils**, choisissez **Ajouter**, puis **Zigbee2MQTT**.
2. Donnez-lui un nom et un lieu.
3. Kiwibi prépare un texte à recopier. Choisissez votre installation au-dessus.

> Ce texte contient un mot de passe, montré une seule fois. Perdu, il se remplace depuis la fiche de Zigbee2MQTT.

### Zigbee2MQTT seul

Choisissez ceci si rien d'autre n'utilise Zigbee2MQTT chez vous.

1. Ouvrez le fichier `configuration.yaml` de Zigbee2MQTT.
2. Remplacez sa partie `mqtt` par le texte de Kiwibi.
3. Redémarrez Zigbee2MQTT.

### Avec Home Assistant

Home Assistant garde tous ses appareils : rien ne change dans Zigbee2MQTT. C'est le module **Mosquitto** qui transmet à Kiwibi.

1. Créez le fichier `/share/mosquitto/kiwibi.conf` avec le texte de Kiwibi.
2. Dans la configuration du module Mosquitto, mettez `active: true` sous `customize`.
3. Redémarrez ce module.

Si vous avez changé l'adresse de base de Zigbee2MQTT (`base_topic`), remplacez `zigbee2mqtt` par la vôtre dans le texte.

## 2. Choisir ses appareils

Fenêtre fermée trop tôt ? Recommencez **Ajouter** : Kiwibi propose de reprendre la liaison qui ne s'est jamais connectée, avec **Le relier**, au lieu d'en créer une deuxième.

Dès que Zigbee2MQTT se connecte, la liste de ses appareils s'ouvre toute seule.

1. Décochez ceux que vous ne voulez pas.
2. Corrigez leur nom et leur pièce si besoin.
3. Choisissez **Ajouter**.

Un appareil que vous ajoutez plus tard dans Zigbee2MQTT est annoncé en haut de **Appareils**.

Kiwibi ne commande **ni les serrures ni les alarmes**, et ne les ajoute pas.

## S'en servir

Ampoules et prises se commandent depuis leur fiche, l'accueil, les scénarios, les ambiances et les commandes programmées.

Kiwibi dit une commande faite quand l'appareil annonce son nouvel état, et pas avant. Sans réponse au bout de 90 secondes, il vous le dit.

## Si Internet ou Zigbee2MQTT s'arrête

Tous ses appareils passent hors ligne ensemble, et vous ne recevez qu'une alerte. Kiwibi ne peut alors plus rien commander. Vos interrupteurs reliés directement en Zigbee continuent de marcher.

| Ce que vous voyez | À vérifier |
|---|---|
| Zigbee2MQTT ne se connecte jamais | Le texte recopié en entier, puis le redémarrage |
| Un seul appareil hors ligne | Sa pile, sa prise, ou un interrupteur mural qui la coupe |
| **N'est plus dans Zigbee2MQTT** | Il y a été supprimé. Kiwibi garde son historique. |

## Ensuite

- Ranger ses appareils par pièce
- Les ampoules
- Ajouter un capteur du commerce
