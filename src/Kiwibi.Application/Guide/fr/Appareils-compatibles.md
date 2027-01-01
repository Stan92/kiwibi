# Est-ce que mon appareil marche avec Kiwibi ?

Avant d'acheter, ou devant une boîte déjà ouverte, Kiwibi vous répond.

## Chercher

1. Ouvrez **Aide** dans le menu.
2. Tapez la marque, la référence écrite sur la boîte, ou ce que c'est : « E2206 », « Shelly », « ampoule IKEA ».

La même recherche est en haut de la fenêtre **Ajouter** de la page « Appareils » : l'appareil touché ouvre directement le bon endroit.

## Les quatre réponses

- **Essayé** : quelqu'un l'a fait marcher avec Kiwibi.
- **Devrait marcher** : Kiwibi connaît sa façon de parler, mais personne ne nous a encore dit l'avoir essayé.
- **Avec un petit ordinateur** : pareil, mais il faut en plus un petit ordinateur toujours allumé, comme un Raspberry Pi. Un appareil Zigbee demande aussi une antenne.
- **Ne marche pas** : la fiche dit pourquoi et, quand c'est possible, par quoi le remplacer.

Touchez un appareil pour ouvrir sa fiche : ce que vous aurez dans Kiwibi, ce qu'il faut en plus, et son guide.

## Il n'est pas dans la liste

Il peut quand même marcher. Kiwibi demande ce que vous lisez sur sa boîte ou dans ses réglages :

- **MQTT, Shelly ou Tasmota** : Kiwibi attend ses messages, puis vous aide à les comprendre. Voir Ajouter un capteur du commerce.
- **Zigbee** : il se décrit tout seul. Voir Relier Zigbee2MQTT.
- **Modbus ou RS485** : Kiwibi explore la machine et montre ce qui bouge. Voir Relier une machine Modbus.

S'il ne parle qu'à l'application de sa marque, Kiwibi ne peut rien recevoir de lui. C'est le cas de presque tout l'électroménager connecté.

## D'où vient la liste

Les appareils Zigbee viennent de la bibliothèque libre de Zigbee2MQTT, les machines Modbus de la bibliothèque libre mbmap. Le reste est tenu à la main. Kiwibi ne promet que ce qu'il sait lire ou commander : une serrure, par exemple, est toujours refusée.
