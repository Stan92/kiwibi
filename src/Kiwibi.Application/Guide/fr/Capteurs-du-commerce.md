# Ajouter un capteur du commerce

Un capteur acheté en magasin peut envoyer ses mesures à Kiwibi, sans rien programmer. Il devient alors un appareil comme les autres : courbes, alertes, scénarios.

Vous avez plutôt des appareils **Zigbee** ? Voyez Relier Zigbee2MQTT. Des capteurs **LoRaWAN** ? Voyez Relier un serveur LoRaWAN.

## Ce qu'il faut

Un capteur qui sait envoyer ses données **en MQTT, avec une liaison chiffrée (TLS)**, ou **à une adresse web (HTTPS)**. C'est écrit dans sa notice ou dans son application. Sans l'un des deux, il ne pourra pas se relier.

Il faut être administrateur, et que votre Kiwibi reçoive les capteurs du commerce. Le choix **Un capteur du commerce** n'apparaît que dans ce cas.

## 1. Lui créer un accès

1. Dans **Appareils**, choisissez **Ajouter**, puis **Un capteur du commerce**.
2. Donnez-lui un nom et un lieu.
3. Kiwibi montre quatre valeurs : serveur, port, identifiant et mot de passe. Recopiez-les dans l'application du capteur, à la rubrique MQTT.
4. Dans cette rubrique, choisissez la liaison chiffrée (TLS), **avec vérification du certificat**.

> Le mot de passe n'est montré qu'une fois. Perdu, il se remplace par **Changer le mot de passe**. Il ne sert qu'à ce capteur : un capteur volé ou vendu ne donne accès à rien d'autre.

**Il envoie plutôt à une adresse web ?** Choisissez **Adresse web (HTTPS)** en haut de la fenêtre. Le nom et le mot de passe sont les mêmes. Recopiez l'adresse, choisissez la méthode **POST** et l'identification **Basic**. Cela sert aussi à un script, à Home Assistant ou à Node-RED. La fenêtre donne une ligne à coller dans un ordinateur, pour essayer.

**Il n'a qu'un seul champ, pour une adresse ?** C'est le cas des Shelly, par leurs « actions ». Dans la même fenêtre, ouvrez **Il ne demande qu'une adresse ?**, puis **Créer l'adresse**. Kiwibi donne une adresse qui contient une clé : recopiez-la, et ajoutez vos valeurs à la fin, par exemple `?temperature=21.4&humidity=48`. Un exemple est donné pour un Shelly Plus H&T.

> Cette adresse est un secret, montré une seule fois. Qui la connaît peut envoyer des mesures à la place de ce capteur, et rien d'autre. Pour la changer ou la retirer : menu ⋮ du capteur, **Adresse avec clé**. Le mot de passe, lui, ne change pas.

Ce choix n'apparaît pas ? Votre Kiwibi ne reçoit qu'en MQTT.

Un capteur sur pile peut mettre plusieurs minutes à parler. Appuyez sur son bouton pour le réveiller. Inutile d'attendre devant l'écran : ses messages sont gardés 7 jours.

## 2. Dire ce que ses messages veulent dire

Chaque marque écrit à sa façon. Kiwibi montre donc ce qu'il a reçu, et vous demande une seule fois ce que c'est.

1. Dans **Appareils**, ouvrez **À qualifier**.
2. Choisissez **Qualifier** à côté du capteur.
3. Pour chaque valeur, dites ce qu'elle mesure. Kiwibi propose une réponse quand il la devine, et signale **À vérifier : Kiwibi hésite** quand il n'est pas sûr.
4. Laissez de côté ce qui ne vous sert pas.
5. Regardez **Ce que cela donnerait**, puis enregistrez.

Au prochain capteur identique, ces réglages sont proposés tout de suite. S'il n'envoie rien de plus que l'autre, **Accepter** suffit.

## Plusieurs capteurs identiques

Vous en installez dix, cinquante ? Kiwibi regroupe ceux qui se ressemblent : même modèle annoncé par le même serveur, ou mêmes valeurs.

1. Dans **À qualifier**, choisissez **Qualifier les 12 ensemble** (le nombre change).
2. Dites une seule fois ce que veut dire chaque valeur. Les exemples viennent de capteurs différents. Puis **Continuer**.
3. Vérifiez la liste : en face de chaque capteur, ce que Kiwibi lit vraiment. Le crayon change son nom ou son lieu.
4. Enregistrez.

Un capteur qui envoie une valeur de plus que les autres, comme une sonde branchée, passe en tête, décoché, avec la raison : mieux vaut le qualifier à part. Un capteur décoché reste dans **À qualifier**.

## Corriger plus tard

Sur la fiche du capteur, **Autres actions**, puis **Ce que veulent dire ses valeurs**. La correction vaut pour **ce capteur seulement**, ou pour **tous ceux du même modèle** qui ont encore les mêmes réglages. Ceux que vous avez réglés à part ne changent pas.

**Il écrit l'heure de sa mesure ?** Dites que cette valeur est **L'heure de la mesure** : ce qu'il envoie en retard se range alors au bon endroit sur la courbe, jusqu'à 30 jours en arrière.

**Le capteur n'est pas encore arrivé ?** Choisissez **Coller un exemple** et collez un message trouvé dans sa notice : il se lit comme s'il venait de lui.

## Commander une prise

Une prise **Shelly** ou **Tasmota** peut aussi s'allumer et s'éteindre depuis Kiwibi. Au départ, elle ne fait qu'envoyer ses mesures : c'est vous qui le permettez, prise par prise.

1. Dans **À qualifier**, gardez la valeur qui dit si elle est en marche.
2. Ouvrez sa fiche, rubrique **États**, puis choisissez **Permettre de commander**.
3. La prise se reconnecte toute seule. Un interrupteur apparaît dans **Commandes**.

> **Ne le permettez pas pour ce qui ne doit jamais se couper** : un congélateur, un chauffage, un appareil médical.

La prise se commande ensuite comme une autre, aussi dans les scénarios, les ambiances et les commandes programmées. Kiwibi dit une commande faite quand la prise annonce son nouvel état, et pas avant.

Pour revenir en arrière : **Autres actions**, puis **Ne plus commander**. Ses mesures continuent d'arriver.

Le bouton n'apparaît pas ? Kiwibi ne sait pas commander ce modèle, ou la valeur « marche » a été laissée de côté.

## Silencieux, et non hors ligne

Un capteur sur pile dort presque tout le temps, et ne prévient pas quand il s'arrête. Kiwibi le dit **silencieux** quand il n'a plus rien envoyé depuis un moment. Ce délai se règle sur sa fiche. Une alerte « hors ligne » part alors, si vous en avez une.

## Si rien n'arrive

- **Le mot de passe** : recopiez-le sans espace, ou changez-le.
- **TLS** : sans liaison chiffrée, le capteur est refusé.
- **Le port** : celui donné par Kiwibi, pas 1883.
- **Données brutes** : certains capteurs envoient des données sans nom ni texte. Kiwibi ne sait pas encore les lire.

## Ensuite

- La fiche d'un appareil
- Les alertes
- Relier Zigbee2MQTT
