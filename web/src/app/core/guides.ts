import { mark } from './translation';
import { readChoice, saveChoice } from './storage';

/** Un passage d'une étape : une phrase, des gestes dans l'ordre, ou une commande à copier et ce que l'on doit voir ensuite. */
export type Passage = { say: string } | { list: string[] } | { copy: string; label: string; see?: string };

export type SchemeCode = 'zigbee' | 'computer' | 'remote' | 'antenna' | 'paste' | 'assistant' | 'pair' | 'choose' | 'wifi' | 'hotspot' | 'plug' | 'values' | 'code' | 'wall' | 'tablet' | 'camera' | 'hub' | 'lorawan';

/** Ce qu'un guide fait d'un capteur ou d'une prise du commerce, dans l'ordre : son accès, ses valeurs à recopier, leur sens, le commander. */
export type SensorWork = 'sensor' | 'values' | 'sort' | 'allow';

/** Une étape, seule sur son écran. Les textes sont des clés ; une commande ne se traduit pas. */
export interface GuideStep {
  code: string;
  name: string;
  scheme?: SchemeCode;
  text: Passage[];
  careful?: string;
  /** Ce qui peut arriver, et quoi faire. */
  troubles: { seen: string; answer: string }[];
  /** Ce qui se fait dans Kiwibi, sans quitter le guide : relier un Zigbee2MQTT ou un serveur LoRaWAN, choisir ses appareils, ajouter une carte, s'occuper d'un capteur. */
  does?: 'link' | 'choose' | 'card' | 'relay' | SensorWork;
  /** Le serveur et le port se saisissent ensemble dans cet appareil. */
  joined?: true;
  /** Il envoie à une adresse web, pas en MQTT. */
  web?: true;
  /** Une page de Kiwibi à ouvrir. Au retour, le guide reprend à cette étape. */
  opens?: { link: string; name: string; tab?: string };
}

/** Ce que la personne a déjà, pour Zigbee2MQTT. */
export type HomeWay = 'none' | 'alone' | 'assistant';
export type WayCode = HomeWay | 'shelly' | 'tasmota' | 'mqtt' | 'web' | 'all';

/** Un chemin du guide, selon ce que la personne a déjà. */
export interface GuideWay {
  code: WayCode;
  /** De quoi le choisir. Un guide à un seul chemin n'en a pas besoin. */
  icon?: string;
  name?: string;
  detail?: string;
  needs: { name: string; detail: string }[];
  /** Son propre film, quand les chemins d'un guide ne se ressemblent pas : « public/films/<code>-<langue>.mp4 ». */
  film?: { code: string; seconds: number };
  steps: GuideStep[];
}

/** Un matériel à installer. */
export interface GuideCard {
  code: string;
  icon: string;
  color: string;
  name: string;
  detail: string;
  /** D'autres mots qui y mènent. Une marque ne se traduit pas. */
  words: string;
}

/** Où sont les fichiers que le guide fait télécharger. */
const deploy = 'https://raw.githubusercontent.com/Stan92/kiwibi/main/deploy';
const files = `${deploy}/zigbee`;

const choose: GuideStep = {
  code: 'choose', name: mark('Choisir vos appareils'), scheme: 'choose', does: 'choose',
  text: [{ say: mark("Kiwibi a reçu la liste de vos appareils Zigbee. Cochez ceux que vous voulez, et dites dans quelle pièce ils sont. Rien ne change dans Zigbee2MQTT.") }],
  careful: mark('Kiwibi ne commande ni les serrures ni les alarmes, et ne les ajoute pas.'),
  troubles: [
    { seen: mark('Un appareil manque dans la liste'), answer: mark("Regardez d'abord s'il est dans Zigbee2MQTT. Kiwibi dit aussi, au bas de la liste, lesquels il ne sait pas lire.") },
    { seen: mark("J'en ajouterai d'autres plus tard"), answer: mark('Ajoutez-les dans Zigbee2MQTT. Kiwibi les annonce ensuite en haut de la page « Appareils ».') },
  ],
};

/** Un petit ordinateur prêt à servir : le début commun des guides qui en demandent un. */
const computer: GuideStep[] = [
  {
    code: 'computer', name: mark('Préparer le petit ordinateur'), scheme: 'computer',
    text: [
      {
        list: [
          mark('Sur votre ordinateur, installez Raspberry Pi Imager, depuis raspberrypi.com/software. Mettez-y la carte mémoire.'),
          mark('Choisissez votre modèle, puis le système « Raspberry Pi OS Lite (64-bit) », rangé dans « Raspberry Pi OS (other) ».'),
          mark("Dans la personnalisation, donnez le nom « maison », puis l'utilisateur « kiwibi » avec un mot de passe solide. Les commandes de ce guide utilisent ces deux noms."),
          mark('Écrivez aussi le nom et le mot de passe de votre Wi-Fi, sauf si vous branchez un câble réseau. Activez SSH, avec mot de passe.'),
          mark("Écrivez la carte, mettez-la dans le petit ordinateur, puis branchez son alimentation. Il n'a besoin ni d'écran ni de clavier."),
        ],
      },
    ],
    careful: mark('Le tout premier démarrage est long : laissez-lui cinq minutes.'),
    troubles: [
      { seen: mark("J'ai déjà un petit ordinateur sous Linux, avec Docker"), answer: mark("Passez à l'étape 3, et remplacez « kiwibi@maison.local » par son utilisateur et son adresse.") },
      { seen: mark("Je me suis trompé dans la personnalisation"), answer: mark("Recommencez l'écriture de la carte : rien d'autre n'est perdu.") },
    ],
  },
  {
    code: 'docker', name: mark('Lui parler, et installer Docker'), scheme: 'remote',
    text: [
      { say: mark("Vous allez écrire au petit ordinateur depuis le vôtre. Ouvrez « PowerShell » sur Windows, ou « Terminal » sur Mac, et copiez chaque commande.") },
      {
        copy: 'ssh kiwibi@maison.local', label: mark('Entrer dans le petit ordinateur'),
        see: mark('La première fois, répondez « yes ». Tapez ensuite le mot de passe : rien ne s\'affiche, c\'est normal.'),
      },
      { say: mark('Docker fait marcher des programmes tout prêts, et les relance seul après une coupure de courant.') },
      { copy: 'curl -fsSL https://get.docker.com -o get-docker.sh && sudo sh get-docker.sh', label: mark('Installer Docker'), see: mark('Beaucoup de lignes, puis un numéro de version.') },
      { copy: 'sudo usermod -aG docker $USER && exit', label: mark("Vous donner le droit de l'utiliser, puis sortir") },
      { copy: 'ssh kiwibi@maison.local', label: mark('Entrer de nouveau') },
      { copy: 'docker compose version', label: mark('Vérifier'), see: mark('« Docker Compose version », et un numéro.') },
    ],
    troubles: [
      { seen: mark('« Could not resolve hostname »'), answer: mark('Il n\'a pas fini de démarrer, ou votre réseau ne connaît pas son nom. Cherchez « maison » dans la page de votre box, et mettez son adresse à la place de « maison.local ».') },
      { seen: mark('« Host identification has changed »'), answer: mark("Vous avez refait la carte mémoire. Tapez « ssh-keygen -R maison.local », puis recommencez.") },
      { seen: mark('« permission denied » avec Docker'), answer: mark('Tapez « exit », puis entrez de nouveau : le droit ne compte qu\'à la connexion suivante.') },
    ],
  },
];

const none: GuideStep[] = [
  ...computer,
  {
    code: 'antenna', name: mark("Brancher l'antenne"), scheme: 'antenna',
    text: [
      { say: mark("Branchez la rallonge sur un port USB noir du petit ordinateur, puis l'antenne au bout. Éloignez-la de lui et de votre box.") },
      { copy: 'ls /dev/serial/by-id/', label: mark("Vérifier qu'il la voit"), see: mark('Une seule ligne, avec le nom de votre antenne.') },
    ],
    careful: mark('Les ports bleus (USB 3) et le Wi-Fi brouillent la radio Zigbee : la rallonge compte vraiment.'),
    troubles: [
      { seen: mark("« No such file or directory »"), answer: mark("Il ne voit pas l'antenne. Essayez un autre port, puis une autre rallonge.") },
      { seen: mark('Plusieurs lignes'), answer: mark("Un autre appareil USB est branché. Retirez-le le temps de l'installation.") },
    ],
  },
  {
    code: 'install', name: mark('Installer Zigbee2MQTT'),
    text: [
      { say: mark('Zigbee2MQTT est un programme libre : il traduit ce que disent vos appareils Zigbee.') },
      { copy: 'mkdir -p ~/zigbee/data && cd ~/zigbee', label: mark('Créer son dossier, et y entrer') },
      { copy: `curl -fsSL ${files}/compose.yaml -o compose.yaml`, label: mark('Prendre sa recette') },
      { copy: `test -e data/configuration.yaml || curl -fsSL ${files}/configuration.yaml -o data/configuration.yaml`, label: mark('Prendre ses réglages') },
      { copy: 'echo "STICK=$(ls /dev/serial/by-id/*)" > .env && cat .env', label: mark('Lui dire où est votre antenne'), see: mark('« STICK= », suivi du nom de votre antenne.') },
    ],
    careful: mark("Ces réglages sont ceux d'une antenne SONOFF ZBDongle-P. Pour une autre, cherchez-la sur zigbee2mqtt.io, page « Adapters », et remplacez « zstack » par le mot indiqué dans data/configuration.yaml."),
    troubles: [
      { seen: mark('« No such file or directory »'), answer: mark("Vous n'êtes plus dans le bon dossier : tapez « cd ~/zigbee », puis recommencez la commande.") },
      { seen: mark('« STICK= », et rien derrière'), answer: mark("L'antenne n'est pas vue : revenez à l'étape 3.") },
    ],
  },
  {
    code: 'link', name: mark('Le relier à Kiwibi'), scheme: 'paste', does: 'link',
    text: [
      { say: mark('Touchez « Préparer la liaison ». Kiwibi écrit un texte pour vous, et vous montre où le coller. Gardez la fenêtre du petit ordinateur ouverte à côté.') },
    ],
    careful: mark("Ce texte contient un mot de passe, montré une seule fois. La liaison est chiffrée, et il n'y a rien à ouvrir sur votre box."),
    troubles: [
      { seen: mark("Rien ne se relie après une minute"), answer: mark('Tapez « docker compose logs --tail 30 » dans le petit ordinateur : la raison est dans les dernières lignes.') },
      { seen: mark('« Antenne absente de .env »'), answer: mark("La dernière commande de l'étape 4 a été oubliée.") },
      { seen: mark('« YAMLException » ou « configuration.yaml is invalid »'), answer: mark("Le texte collé a perdu une ligne ou ses espaces du début. Recommencez la copie en entier.") },
    ],
  },
  {
    code: 'pair', name: mark('Ajouter votre premier appareil'), scheme: 'pair', does: 'choose',
    text: [
      { say: mark("Zigbee2MQTT a sa propre page. Elle n'est ouverte à personne d'autre : pour y aller, sortez du petit ordinateur avec « exit », puis revenez par cette commande.") },
      { copy: 'ssh -L 8080:localhost:8080 kiwibi@maison.local', label: mark('Entrer, avec accès à la page') },
      { copy: 'http://localhost:8080', label: mark('À ouvrir dans votre navigateur, sur ce même ordinateur') },
      {
        list: [
          mark("En haut de cette page, autorisez l'ajout (« Permit join »). Vous avez un peu plus de quatre minutes."),
          mark("Mettez votre appareil sous tension, tout près de l'antenne. Une ampoule neuve clignote, puis s'arrête."),
          mark('Donnez-lui un nom clair, comme « Lampe du salon ».'),
        ],
      },
    ],
    careful: mark("Un appareil déjà utilisé ailleurs doit d'abord être remis à neuf : sa notice dit comment."),
    troubles: [
      { seen: mark("L'appareil n'apparaît pas"), answer: mark("Rapprochez-le de l'antenne, remettez-le à neuf, puis autorisez l'ajout de nouveau.") },
      { seen: mark("La page ne s'ouvre pas"), answer: mark('Gardez ouverte la fenêtre de la commande : sans elle, la page se ferme.') },
      { seen: mark("L'ampoule passe souvent hors ligne"), answer: mark("Un interrupteur mural lui coupe le courant. Laissez-le allumé, et commandez l'ampoule depuis Kiwibi.") },
    ],
  },
];

const alone: GuideStep[] = [
  {
    code: 'link', name: mark('Le relier à Kiwibi'), scheme: 'paste', does: 'link',
    text: [
      {
        list: [
          mark('Touchez « Préparer la liaison » : Kiwibi écrit un texte pour vous.'),
          mark('Ouvrez le fichier configuration.yaml de Zigbee2MQTT, et remplacez sa partie « mqtt » par ce texte.'),
          mark('Redémarrez Zigbee2MQTT.'),
        ],
      },
    ],
    careful: mark("Si un autre programme lit déjà vos messages Zigbee, il ne les recevra plus. Dans ce cas, revenez en arrière et prenez « Oui, avec Home Assistant »."),
    troubles: [
      { seen: mark('Où est configuration.yaml ?'), answer: mark("Dans le dossier de données de Zigbee2MQTT. Avec Docker, c'est celui qui est relié à « /app/data ».") },
      { seen: mark("Rien ne se relie après une minute"), answer: mark('Le texte a peut-être perdu une ligne, ou Zigbee2MQTT n\'a pas redémarré. Son journal dit pourquoi.') },
    ],
  },
  choose,
];

const assistant: GuideStep[] = [
  {
    code: 'link', name: mark('Le relier à Kiwibi'), scheme: 'assistant', does: 'link',
    text: [
      { say: mark("Home Assistant garde tous ses appareils, et rien ne change dans Zigbee2MQTT. C'est le module Mosquitto qui envoie une copie à Kiwibi.") },
      {
        list: [
          mark('Touchez « Préparer la liaison » : Kiwibi écrit un texte pour vous.'),
          mark('Dans Home Assistant, créez le fichier /share/mosquitto/kiwibi.conf avec ce texte. Le module « File editor » le permet.'),
          mark('Dans la configuration du module Mosquitto, mettez « active: true » sous « customize », puis redémarrez ce module.'),
        ],
      },
    ],
    careful: mark("Pas encore essayé avec un vrai Home Assistant : dites-nous si une étape n'est pas claire."),
    troubles: [
      { seen: mark("Je n'ai pas le module Mosquitto"), answer: mark("Zigbee2MQTT parle alors à un autre serveur MQTT. S'il s'agit d'un Mosquitto, le même texte va dans sa configuration.") },
      { seen: mark("J'ai changé l'adresse de base de Zigbee2MQTT"), answer: mark('Remplacez « zigbee2mqtt » par la vôtre dans les deux dernières lignes du texte.') },
      { seen: mark('J\'utilise ZHA, pas Zigbee2MQTT'), answer: mark('ZHA ne se relie pas à Kiwibi.') },
    ],
  },
  choose,
];

const thing = { name: mark('Une ampoule, une prise ou un capteur Zigbee'), detail: mark('La mention « Zigbee » est sur la boîte') };

/** Le code de connexion se colle dans le terminal : il n'entre ni dans une commande, ni dans son historique. */
const giveCode: Passage = {
  copy: 'read -r CODE && echo "KIWIBI_CODE=\'$CODE\'" >> .env', label: mark('Lui donner le code'), see: mark('Rien ne s\'affiche : collez le code de connexion, puis appuyez sur Entrée.'),
};

/** Après l'ordinateur et Docker, ou sans eux pour qui les a déjà. */
const box: GuideStep[] = [
  {
    code: 'wires', name: mark("Brancher l'adaptateur à la machine"),
    text: [
      {
        list: [
          mark('Coupez le courant de la machine avant de toucher à ses fils.'),
          mark("Reliez la borne « A » de l'adaptateur à la borne « A » de la machine (ou « A+ », « D+ »), et « B » à « B » (ou « B- », « D- »)."),
          mark("Remettez le courant, puis branchez l'adaptateur sur un port USB du petit ordinateur."),
        ],
      },
      { copy: 'ls /dev/serial/by-id/', label: mark("Vérifier qu'il le voit"), see: mark('Une seule ligne, avec le nom de votre adaptateur.') },
    ],
    careful: mark("Dans une armoire électrique, ce branchement est l'affaire d'un électricien. Une machine reliée au réseau par un câble n'a pas besoin d'adaptateur."),
    troubles: [
      { seen: mark('« No such file or directory »'), answer: mark("Il ne voit pas l'adaptateur. Essayez un autre port USB.") },
      { seen: mark('Je ne sais pas quelle borne est A ou B'), answer: mark("Essayez dans un sens, puis dans l'autre : les inverser n'abîme rien, la machine ne répond simplement pas.") },
    ],
  },
  {
    code: 'code', name: mark('Créer le boîtier dans Kiwibi'), scheme: 'code', does: 'card',
    text: [{ say: mark('Pour Kiwibi, le boîtier est une carte. Touchez « Ajouter ma carte », donnez-lui un nom, comme « Boîtier de la cave », puis copiez son code de connexion : il sert à l\'étape suivante.') }],
    careful: mark("Ce code contient une clé, montrée une seule fois. Ne l'envoyez à personne."),
    troubles: [{ seen: mark("J'ai fermé la fenêtre sans copier le code"), answer: mark('Sur la page du boîtier, « Autres actions », « Changer la clé » en donne un autre.') }],
  },
  {
    code: 'install', name: mark('Installer le programme de Kiwibi'),
    text: [
      { copy: 'mkdir -p ~/modbus && cd ~/modbus', label: mark('Créer son dossier, et y entrer') },
      { copy: `curl -fsSL ${deploy}/modbus/compose.yaml -o compose.yaml`, label: mark('Prendre sa recette') },
      { copy: 'echo "MODBUS_ADAPTER=\'$(ls /dev/serial/by-id/*)\'" > .env && cat .env', label: mark('Lui dire où est votre adaptateur'), see: mark('« MODBUS_ADAPTER= », suivi du nom de votre adaptateur.') },
      giveCode,
      { copy: 'docker compose up -d', label: mark('Le démarrer'), see: mark('« Started ». Dans Kiwibi, le boîtier passe en ligne.') },
    ],
    troubles: [
      { seen: mark('Le boîtier reste hors ligne'), answer: mark('Tapez « docker compose logs --tail 30 » : la raison est dans les dernières lignes.') },
      { seen: mark('« no such device »'), answer: mark("L'adaptateur a été débranché, ou son nom a changé : refaites la commande qui dit où il est.") },
    ],
  },
  {
    code: 'describe', name: mark('Ajouter la machine'), scheme: 'values', opens: { link: '/machines/new', name: mark('Ajouter une machine') },
    text: [
      { say: mark("Cherchez son modèle : s'il est connu, ses valeurs sont déjà prêtes. Sinon, Kiwibi explore la machine avec vous, ou lit les numéros de sa notice.") },
    ],
    careful: mark('Au départ, Kiwibi ne fait que lire la machine : il ne peut rien y dérégler. Vous pourrez permettre de la commander, plus tard, réglage par réglage.'),
    troubles: [
      { seen: mark('La machine ne répond pas'), answer: mark("Kiwibi vous montre quoi vérifier, et sait chercher son adresse et sa vitesse à votre place.") },
      { seen: mark("Les valeurs n'ont aucun sens"), answer: mark("Ce n'est sans doute pas le bon modèle. Retirez-les, puis explorez la machine.") },
      { seen: mark('Je veux aussi la commander'), answer: mark("Sur la page de la machine : « Autres actions », puis « La commander ». Kiwibi vous dit quoi régler sur le boîtier.") },
    ],
  },
];

const pi = { name: mark('Un petit ordinateur'), detail: mark('Un Raspberry Pi 4 ou 5, avec sa carte mémoire et son alimentation') };
const ready = mark('Avez-vous déjà un petit ordinateur toujours allumé ?');
const readyUnsure = [
  { seen: mark("J'ai un Raspberry Pi, mais je ne connais pas Docker"), answer: mark("Répondez « Non », et passez la première étape : la deuxième l'installe.") },
  { seen: mark("J'ai un ordinateur sous Windows, ou un Mac"), answer: mark("Il sert à tout préparer, mais ce guide installe le programme sur un petit ordinateur à part. Répondez « Non ».") },
];

const machineNeeds = [
  { name: mark('Un adaptateur USB vers RS485'), detail: mark('Inutile si la machine est sur votre réseau') },
  { name: mark('La machine et, si possible, sa notice'), detail: mark('« Modbus » ou « RS485 » y est écrit') },
];
const machineWays: GuideWay[] = [
  {
    code: 'none', icon: 'bi-x-circle', name: mark('Non'), detail: mark('On part de zéro'),
    needs: [pi, ...machineNeeds], steps: [...computer, ...box],
  },
  { code: 'alone', icon: 'bi-check-circle', name: mark('Oui, avec Docker'), detail: mark('Un Raspberry Pi 64 bits, ou un ordinateur sous Linux'), needs: machineNeeds, steps: box },
];

/** Après l'ordinateur et Docker, ou sans eux pour qui les a déjà. */
const camera: GuideStep[] = [
  {
    code: 'camera', name: mark('Préparer la caméra'), scheme: 'hotspot',
    text: [
      {
        list: [
          mark("Installez d'abord la caméra avec l'application de sa marque, et mettez-la sur votre Wi-Fi."),
          mark('Donnez-lui un mot de passe long, sans apostrophe, qui ne sert à rien d\'autre.'),
          mark('Activez « RTSP » et « ONVIF ». Chez Reolink : la roue dentée, « Plus de fonctions », « Réglages réseau avancés », « Réglages du serveur ».'),
          mark("Dans la page de votre box, réservez l'adresse de la caméra (rubrique « DHCP »), et notez-la. Elle ressemble à 192.168.1.50."),
        ],
      },
    ],
    careful: mark('Prévenez les personnes filmées, et ne filmez ni la rue ni les voisins : des règles existent, selon le pays.'),
    troubles: [
      { seen: mark('Je ne trouve ni « RTSP » ni « ONVIF »'), answer: mark("Cherchez ces deux mots dans sa notice. Si elle ne les connaît pas, elle ne parle qu'à l'application de sa marque, et ne peut pas se relier à Kiwibi.") },
      { seen: mark('Je ne trouve pas son adresse'), answer: mark("Elle est dans son application, avec les informations sur le réseau, ou dans la liste des appareils de votre box.") },
      { seen: mark("Ma box ne sait pas réserver une adresse"), answer: mark("Continuez quand même. Si la caméra passe un jour hors ligne, son adresse a sans doute changé : refaites l'étape de l'installation.") },
    ],
  },
  {
    code: 'code', name: mark('Créer la caméra dans Kiwibi'), scheme: 'code', does: 'card',
    text: [{ say: mark("Pour Kiwibi, la caméra est une carte. Touchez « Ajouter ma carte », donnez-lui un nom, comme « Caméra de l'entrée », puis copiez son code de connexion : il sert à l'étape suivante.") }],
    careful: mark("Ce code contient une clé, montrée une seule fois. Ne l'envoyez à personne."),
    troubles: [{ seen: mark("J'ai fermé la fenêtre sans copier le code"), answer: mark("Sur la page de la caméra, « Autres actions », « Changer la clé » en donne un autre.") }],
  },
  {
    code: 'install', name: mark('Installer la passerelle'), scheme: 'remote',
    text: [
      { say: mark('La passerelle est le programme qui regarde la caméra et envoie ses photos. Copiez ces commandes une par une.') },
      { copy: 'ssh kiwibi@maison.local', label: mark('Entrer dans le petit ordinateur') },
      { copy: 'mkdir -p ~/passerelle && cd ~/passerelle && touch .env && chmod 600 .env', label: mark('Créer son dossier, et y entrer') },
      { copy: `curl -fsSL ${deploy}/gateway/compose.yaml -o compose.yaml`, label: mark('Prendre sa recette') },
      { copy: 'read -r ADDRESS && echo "CAMERA_ADDRESS=\'$ADDRESS\'" > .env', label: mark("Lui dire où est la caméra"), see: mark("Rien ne s'affiche : tapez l'adresse de la caméra, puis appuyez sur Entrée.") },
      { copy: 'read -rs PASS && echo "CAMERA_PASSWORD=\'$PASS\'" >> .env', label: mark('Lui donner le mot de passe de la caméra'), see: mark("Rien ne s'affiche, même quand vous tapez : c'est normal. Finissez par Entrée.") },
      giveCode,
      { copy: 'cut -d= -f1 .env', label: mark('Vérifier'), see: mark('Trois lignes : CAMERA_ADDRESS, CAMERA_PASSWORD et KIWIBI_CODE.') },
      { copy: 'docker compose up -d', label: mark('Le démarrer'), see: mark('« Started ». Dans Kiwibi, la caméra passe en ligne en moins de deux minutes.') },
    ],
    careful: mark('Ce guide relie une seule caméra : le refaire avec une autre remplacerait la première.'),
    troubles: [
      { seen: mark('La caméra reste hors ligne'), answer: mark('Tapez « docker compose logs --tail 30 » : la raison est dans les dernières lignes.') },
      { seen: mark('« Liaison avec Kiwibi impossible »'), answer: mark("Le code de connexion est incomplet, ou a été remplacé. Refaites les commandes à partir de l'adresse de la caméra.") },
      { seen: mark('« Événements de la caméra indisponibles »'), answer: mark("Vérifiez l'adresse, le mot de passe, et que « ONVIF » est bien activé dans la caméra.") },
      { seen: mark('« Vidéo de la caméra illisible »'), answer: mark("Vérifiez que « RTSP » est activé. Pour une autre marque que Reolink, la page « Relier une caméra IP » du guide complet dit quoi changer.") },
      { seen: mark("Le compte de la caméra n'est pas « admin »"), answer: mark("Tapez « echo \"CAMERA_USER='son nom'\" >> .env », puis « docker compose up -d ».") },
      { seen: mark('« Your kernel does not support memory limit capabilities »'), answer: mark("C'est sans gravité : tout marche sans cette limite.") },
    ],
  },
  {
    code: 'try', name: mark('Prendre une première photo'), opens: { link: '/devices', name: mark('Ouvrir « Appareils »') },
    text: [
      {
        list: [
          mark('Ouvrez la fiche de la caméra, et touchez « Prendre une photo ». Elle arrive dans « Photos ».'),
          mark("Passez ensuite devant la caméra : une photo part à chaque personne qu'elle reconnaît."),
          mark("Pour être prévenu sur votre téléphone, ajoutez une alerte sur « Personne détectée »."),
          mark("Si la fiche a un onglet « Direct », un administrateur peut l'allumer pour voir la caméra à distance."),
        ],
      },
    ],
    careful: mark('La vidéo reste chez vous : seules les photos partent vers Kiwibi, et le direct quand quelqu\'un le regarde.'),
    troubles: [
      { seen: mark('Aucune photo quand je passe'), answer: mark("Dans « Commandes », mettez « Photos envoyées » sur « Tout mouvement » : votre caméra ne sait peut-être pas reconnaître une personne.") },
      { seen: mark("L'image est à l'envers, comme dans un miroir"), answer: mark("Cela se règle dans l'application de la caméra, avec son affichage.") },
      { seen: mark('Trop de photos'), answer: mark("Allongez « Temps minimal entre deux photos », dans « Commandes ».") },
    ],
  },
];

const cameraNeeds = [
  { name: mark('Une caméra qui propose « ONVIF » et « RTSP »'), detail: mark("C'est écrit dans sa notice. Essayé avec la Reolink E1 Pro") },
  { name: mark("L'accès à la page de votre box"), detail: mark("Pour que la caméra garde toujours la même adresse") },
];
const cameraWays: GuideWay[] = [
  { code: 'none', icon: 'bi-x-circle', name: mark('Non'), detail: mark('On part de zéro'), needs: [pi, ...cameraNeeds], steps: [...computer, ...camera] },
  { code: 'alone', icon: 'bi-check-circle', name: mark('Oui, avec Docker'), detail: mark('Un Raspberry Pi 64 bits, ou un ordinateur sous Linux'), needs: cameraNeeds, steps: camera },
];

const piWays: GuideWay[] = [
  {
    code: 'all',
    needs: [
      { name: mark('Un Raspberry Pi 4 ou 5'), detail: mark('Essayé avec un Raspberry Pi 4') },
      { name: mark('Son alimentation officielle'), detail: mark("Un chargeur de téléphone est souvent trop faible") },
      { name: mark('Une carte microSD, et de quoi la lire'), detail: mark("32 Go suffisent. Tout ce qu'elle contient sera effacé") },
      { name: mark('Un câble réseau, ou votre Wi-Fi'), detail: mark('Le câble est plus sûr pour un appareil toujours allumé') },
      { name: mark('Votre ordinateur, pour tout préparer'), detail: mark('Windows, Mac ou Linux') },
    ],
    steps: [
      ...computer,
      {
        code: 'care', name: mark('Le garder en bonne santé'), opens: { link: '/help', name: mark('Choisir ce que vous voulez relier') },
        text: [
          { say: mark("Dans la page de votre box, réservez son adresse (rubrique « DHCP ») : vous le retrouverez toujours au même endroit.") },
          { copy: 'sudo apt update && sudo apt full-upgrade -y', label: mark('Mettre son système à jour'), see: mark("Beaucoup de lignes, puis de nouveau l'invite. À refaire de temps en temps.") },
          { copy: 'sudo reboot', label: mark('Le redémarrer'), see: mark("La liaison se coupe : il redémarre. Attendez deux minutes avant d'y entrer de nouveau.") },
          { say: mark("Il est prêt, et un seul suffit pour tout. Dans le guide Zigbee, commencez à l'étape 3. Pour une caméra ou une machine, répondez « Oui, avec Docker ».") },
        ],
        careful: mark("Avant de le débrancher, tapez « sudo poweroff » et attendez une minute : couper le courant d'un coup peut abîmer la carte mémoire."),
        troubles: [
          { seen: mark("J'ai oublié son mot de passe"), answer: mark("Il ne se retrouve pas. Refaites la carte mémoire à l'étape 1, puis ce que vous y aviez installé.") },
          { seen: mark('Il ne répond plus'), answer: mark('Débranchez-le dix secondes, rebranchez-le, et attendez cinq minutes. Les programmes installés par nos guides repartent seuls.') },
        ],
      },
    ],
  },
];

/** Un guide pas à pas. */
export interface Guide {
  code: string;
  name: string;
  intro: string;
  scheme: SchemeCode;
  /** La durée de son film, en secondes : « public/films/<code>-<langue>.mp4 ». */
  film?: number;
  /** La question qui choisit le chemin, et de quoi aider qui ne sait pas y répondre. Sans elle, il n'y a qu'un chemin. */
  question?: string;
  /** Où l'on va une fois fini, si ce n'est pas vers les appareils. */
  end?: string;
  unsure?: { seen: string; answer: string }[];
  ways: GuideWay[];
}

const zigbeeWays: GuideWay[] = [
  {
    code: 'none', icon: 'bi-box-seam', name: mark('Non'), detail: mark('On installe tout, pas à pas'), steps: none,
    needs: [
      { name: mark('Une antenne Zigbee USB, et une rallonge USB'), detail: mark('Essayé avec la SONOFF ZBDongle-P') },
      { name: mark('Un petit ordinateur toujours allumé, et sa carte mémoire'), detail: mark('Essayé avec un Raspberry Pi 4') },
      { name: mark('Un câble réseau, ou votre Wi-Fi'), detail: mark('Rien à ouvrir sur votre box') },
      { name: mark('Votre ordinateur, pour tout préparer'), detail: mark('Windows, Mac ou Linux') },
      thing,
    ],
  },
  {
    code: 'alone', icon: 'bi-diagram-3', name: mark('Oui, seul'), detail: mark("Rien d'autre ne lit ses messages"), steps: alone,
    needs: [{ name: mark('Le droit de changer ses réglages'), detail: mark('Le fichier configuration.yaml') }],
  },
  {
    code: 'assistant', icon: 'bi-house-gear', name: mark('Oui, avec Home Assistant'), detail: mark('Home Assistant garde tout'), steps: assistant,
    needs: [{ name: mark('Un compte administrateur de Home Assistant'), detail: mark('Pour régler le module Mosquitto') }],
  },
];

const sort: GuideStep = {
  code: 'sort', name: mark('Dire ce que ses messages veulent dire'), scheme: 'values', does: 'sort',
  text: [
    { say: mark('Chaque marque écrit à sa façon. Kiwibi vous montre ce qu\'il a reçu, et vous demande une seule fois ce que c\'est.') },
    {
      list: [
        mark('Touchez « Qualifier », à côté de votre appareil.'),
        mark('Pour chaque valeur, vérifiez ce que propose Kiwibi, ou choisissez vous-même. Laissez de côté ce qui ne vous sert pas.'),
        mark('Regardez « Ce que cela donnerait », puis enregistrez.'),
      ],
    },
  ],
  troubles: [
    { seen: mark("Il n'y a encore rien à lire"), answer: mark("Il n'a rien envoyé, ou ses réglages ne sont pas les bons : reprenez l'étape précédente. Ses messages sont gardés 7 jours.") },
    { seen: mark("Je ne reconnais pas une valeur"), answer: mark('Laissez-la de côté : vous pourrez y revenir plus tard.') },
  ],
};

/** Où recopier les valeurs dépend de la marque : c'est l'étape d'après. */
const access = (careful?: string): GuideStep => ({
  code: 'access', name: mark('Créer son accès dans Kiwibi'), scheme: 'wifi', does: 'sensor', careful,
  text: [
    { say: mark("Touchez « Créer son accès », et donnez-lui un nom et un lieu. Kiwibi passe alors à l'étape suivante, avec les valeurs à recopier.") },
  ],
  troubles: [
    { seen: mark("J'ai quitté le guide avant d'avoir tout recopié"), answer: mark("Le mot de passe n'est montré qu'une fois. L'étape suivante vous en propose un autre.") },
  ],
});

const allowed: GuideStep = {
  code: 'allow', name: mark("L'allumer et l'éteindre depuis Kiwibi"), scheme: 'plug', does: 'allow',
  text: [
    { say: mark("Au départ, la prise ne fait qu'envoyer ses mesures. C'est vous qui permettez de la commander.") },
    { say: mark('La prise se reconnecte ensuite toute seule, et un interrupteur apparaît sur sa fiche, dans « Commandes ».') },
  ],
  careful: mark('Ne le permettez pas pour ce qui ne doit jamais se couper : un congélateur, un chauffage, un appareil médical.'),
  troubles: [
    { seen: mark("Le bouton n'apparaît pas"), answer: mark("La valeur qui dit si la prise est en marche a été laissée de côté à l'étape précédente, ou Kiwibi ne sait pas commander ce modèle.") },
  ],
};

const plugWays: GuideWay[] = [
  {
    code: 'shelly', icon: 'bi-plug', name: mark('Une Shelly'), detail: mark('Plus, Pro ou Gen3, par exemple'),
    needs: [
      { name: mark('Une prise Shelly récente'), detail: mark('Pas encore essayé avec une vraie prise') },
      { name: mark('Votre Wi-Fi et son mot de passe'), detail: mark('Le réseau 2,4 GHz') },
    ],
    steps: [
      {
        code: 'network', name: mark('La mettre sur votre Wi-Fi'), scheme: 'hotspot',
        text: [
          {
            list: [
              mark('Branchez la prise. Elle crée son propre Wi-Fi, qui porte le nom de la prise.'),
              mark('Connectez-y votre téléphone ou votre ordinateur.'),
              mark("Ouvrez la page ci-dessous, puis « Settings », « Wi-Fi ». Choisissez votre réseau et tapez son mot de passe."),
              mark("Notez l'adresse qu'elle affiche ensuite, puis revenez sur votre Wi-Fi habituel."),
            ],
          },
          { copy: 'http://192.168.33.1', label: mark('La page de la prise') },
        ],
        careful: mark('La prise coupe son propre Wi-Fi après un quart d\'heure. Rebranchez-la pour le retrouver.'),
        troubles: [{ seen: mark('Elle est déjà dans l\'application Shelly'), answer: mark("Elle est donc déjà sur votre Wi-Fi. Cherchez son adresse dans l'application ou dans la page de votre box, et passez à la suite.") }],
      },
      access(),
      {
        code: 'settings', name: mark('Recopier les réglages dans la prise'), scheme: 'code', does: 'values', joined: true,
        text: [
          {
            list: [
              mark("Ouvrez la page de la prise par son adresse, puis « Settings », « Connectivity », « MQTT », et cochez la case."),
              mark('Collez « Serveur et port », donné plus bas, tel quel dans le champ du serveur.'),
              mark("Collez le nom d'utilisateur et le mot de passe."),
              mark('Activez la liaison chiffrée, « SSL » ou « TLS ». Si elle vous donne le choix, prenez celle qui vérifie le certificat avec les autorités intégrées.'),
              mark('Cochez « RPC status notifications over MQTT » et « Generic status update over MQTT ».'),
              mark('Enregistrez, et laissez la prise redémarrer.'),
            ],
          },
        ],
        careful: mark("Écrit d'après la documentation de Shelly : les mots peuvent changer un peu selon le modèle."),
        troubles: [
          { seen: mark('Kiwibi attend toujours son premier message'), answer: mark("Vérifiez le port après les deux-points, puis l'option chiffrée : sans elle, Kiwibi refuse la prise.") },
          { seen: mark('La puissance arrive, mais pas « en marche »'), answer: mark('« Generic status update over MQTT » n\'est pas cochée.') },
        ],
      },
      sort, allowed,
    ],
  },
  {
    code: 'tasmota', icon: 'bi-cpu', name: mark('Une Tasmota'), detail: mark('Une prise avec le programme libre Tasmota'),
    needs: [
      { name: mark('Une prise Tasmota avec une puce ESP32'), detail: mark("Celles à puce ESP8266 ne savent pas chiffrer d'origine") },
      { name: mark('Elle est déjà sur votre Wi-Fi'), detail: mark('Pas encore essayé avec une vraie prise') },
    ],
    steps: [
      access(mark("Cherchez d'abord la puce de la prise, dans sa notice ou dans la page « Information » de Tasmota. Avec une ESP8266, la liaison ne marchera pas.")),
      {
        code: 'settings', name: mark('Recopier les réglages dans la prise'), scheme: 'code', does: 'values',
        text: [
          {
            list: [
              mark('Ouvrez la page de la prise, puis « Configuration », « Configure Other ». Vérifiez que « MQTT Enable » est coché.'),
              mark("Dans « Configuration », « Configure MQTT », collez le serveur dans « Host », le port dans « Port », puis le nom d'utilisateur et le mot de passe dans « User » et « Password »."),
              mark('Enregistrez, puis ouvrez « Console » et envoyez la commande ci-dessous.'),
            ],
          },
          { copy: 'SetOption103 1', label: mark('Chiffrer la liaison') },
        ],
        careful: mark("Écrit d'après la documentation de Tasmota, pas encore essayé."),
        troubles: [
          { seen: mark('Kiwibi attend toujours son premier message'), answer: mark('Regardez « Console », dans la page de la prise : elle montre ses essais de connexion.') },
          { seen: mark("« SetOption103 » n'est pas reconnu"), answer: mark('Ce programme ne sait pas chiffrer. Il faut la version « tasmota32 ».') },
        ],
      },
      sort, allowed,
    ],
  },
];

const sensorAccess = access(mark("Ce mot de passe ne sert qu'à ce capteur : volé ou vendu, il ne donne accès à rien d'autre."));

const sensorWays: GuideWay[] = [
  {
    code: 'mqtt', icon: 'bi-broadcast', name: mark('En MQTT'), detail: mark('La plupart des capteurs Wi-Fi, comme Shelly ou Tasmota'), film: { code: 'sensor', seconds: 24 },
    needs: [
      { name: mark('Un capteur qui envoie en MQTT, avec une liaison chiffrée (TLS)'), detail: mark("C'est écrit dans sa notice ou dans son application. Sans ces deux mots, il ne pourra pas se relier.") },
      { name: mark('Sa notice, ou son application'), detail: mark('Pour trouver sa page de réglages') },
    ],
    steps: [
      sensorAccess,
      {
        code: 'settings', name: mark('Recopier les réglages dans le capteur'), scheme: 'code', does: 'values',
        text: [
          {
            list: [
              mark('Dans son application ou sa page, cherchez la rubrique « MQTT », et activez-la.'),
              mark("Collez le serveur, le port, le nom d'utilisateur et le mot de passe."),
              mark('Choisissez la liaison chiffrée (TLS ou SSL), avec vérification du certificat.'),
              mark('Enregistrez. Sur pile, appuyez sur son bouton pour le réveiller : il peut mettre plusieurs minutes à parler.'),
            ],
          },
        ],
        troubles: [
          { seen: mark('Il ne demande pas de port'), answer: mark("Écrivez-le après l'adresse du serveur, séparé par deux-points.") },
          { seen: mark('Kiwibi attend toujours son premier message'), answer: mark("Recopiez le mot de passe sans espace, et vérifiez que le port n'est pas 1883 : c'est celui de la liaison non chiffrée.") },
          { seen: mark("Le capteur n'est pas encore arrivé"), answer: mark("Dans « À qualifier », « Coller un exemple » lit un message trouvé dans sa notice, comme s'il venait de lui.") },
        ],
      },
      sort,
    ],
  },
  {
    code: 'web', icon: 'bi-globe2', name: mark('À une adresse web'), detail: mark('HTTP ou « webhook » : un capteur, un script, Home Assistant, Node-RED'), film: { code: 'sensor-web', seconds: 32 },
    needs: [
      { name: mark('Un appareil qui envoie à une adresse web (HTTPS)'), detail: mark('Sa page parle de « HTTP », « webhook », « URL » ou « POST »') },
      { name: mark('Sa page de réglages'), detail: mark("Pour y recopier une adresse, un nom et un mot de passe") },
    ],
    steps: [
      sensorAccess,
      {
        code: 'settings', name: mark("Recopier l'adresse dans l'appareil"), scheme: 'code', does: 'values', web: true,
        text: [
          {
            list: [
              mark('Dans sa page de réglages, cherchez « HTTP », « webhook » ou « URL ».'),
              mark("Collez l'adresse, et choisissez la méthode POST."),
              mark("Choisissez l'identification « Basic », puis collez le nom d'utilisateur et le mot de passe."),
              mark("S'il propose un format, prenez JSON. Enregistrez."),
            ],
          },
        ],
        troubles: [
          { seen: mark("Il ne demande ni nom ni mot de passe"), answer: mark("Ouvrez « Il ne demande qu'une adresse ? », plus haut : Kiwibi vous donne une adresse qui contient une clé. Ajoutez vos valeurs à la fin.") },
          { seen: mark('Il ne connaît que la méthode GET'), answer: mark("Prenez aussi l'adresse avec clé : elle accepte GET, avec vos valeurs écrites à la fin.") },
          { seen: mark('Kiwibi attend toujours son premier message'), answer: mark("Recopiez le mot de passe sans espace, et vérifiez que l'adresse commence par « https ».") },
        ],
      },
      sort,
    ],
  },
];

const relayWays: GuideWay[] = [
  {
    code: 'all',
    needs: [
      { name: mark('Un serveur LoRaWAN déjà en marche'), detail: mark('ChirpStack 4, Actility ThingPark X ou The Things Stack 3') },
      { name: mark('Le droit d\'y ajouter une intégration'), detail: mark("Sinon, demandez à la personne qui s'en occupe") },
      { name: mark('Vos capteurs, visibles dans ce serveur'), detail: mark('Ils y envoient déjà leurs messages') },
    ],
    steps: [
      {
        code: 'decoder', name: mark('Vérifier que vos capteurs sont décodés'), scheme: 'values',
        text: [
          { say: mark("Un capteur LoRaWAN envoie des données serrées, illisibles telles quelles. Un décodeur, réglé dans votre serveur, en fait des valeurs avec un nom.") },
          {
            list: [
              mark("Dans votre serveur, ouvrez un de vos capteurs, puis son dernier message."),
              mark('Vous y lisez des noms et des nombres, comme « temperature: 4.2 » ? Tout est prêt.'),
              mark("Vous n'y voyez qu'une suite de lettres et de chiffres ? Ajoutez le décodeur donné par le fabricant du capteur."),
            ],
          },
        ],
        troubles: [
          { seen: mark('Je ne trouve pas où mettre le décodeur'), answer: mark("Selon le serveur, il s'appelle « codec », « payload formatter » ou « driver », et se règle le plus souvent pour tout un modèle de capteurs.") },
          { seen: mark("Le fabricant n'en donne pas"), answer: mark("Cherchez le nom du modèle avec le mot « decoder ». Sans décodeur, Kiwibi ne peut pas lire ses mesures.") },
        ],
      },
      {
        code: 'relay', name: mark('Relier votre serveur à Kiwibi'), scheme: 'code', does: 'relay',
        text: [
          {
            list: [
              mark('Touchez « Préparer la liaison », et donnez un nom et un lieu à votre serveur.'),
              mark("Choisissez ChirpStack, Actility ou The Things Stack : Kiwibi montre où aller, et quoi recopier."),
              mark('Enregistrez dans votre serveur. Le premier envoi part avec la prochaine mesure d\'un capteur.'),
            ],
          },
        ],
        careful: mark("Le mot de passe n'est montré qu'une fois. Avec Actility, activez « Strict Mode » : sans lui, ce qui est envoyé pendant une coupure est perdu."),
        troubles: [
          { seen: mark("J'ai fermé la fenêtre avant d'avoir tout recopié"), answer: mark('Ouvrez la fiche du serveur dans « Appareils » : « Changer le mot de passe » remontre tout.') },
          { seen: mark("Rien n'arrive"), answer: mark("Beaucoup de capteurs n'envoient qu'une fois par heure. Vérifiez ensuite que le format est JSON, et que la valeur de l'en-tête est recopiée en entier, « Basic » compris.") },
        ],
      },
      {
        code: 'arrivals', name: mark('Dire ce que mesurent vos capteurs'), opens: { link: '/devices', tab: 'sensors', name: mark('Ouvrir « À qualifier »') },
        text: [
          { say: mark("Chaque capteur apparaît tout seul dans « À qualifier », à son premier message, avec le nom qu'il a dans votre serveur.") },
          {
            list: [
              mark('Plusieurs capteurs du même modèle se qualifient ensemble : vous dites une seule fois ce que veut dire chaque valeur, puis vous vérifiez la liste.'),
              mark('Un capteur seul : touchez « Qualifier », et vérifiez ce que propose Kiwibi pour chaque valeur.'),
              mark("Ensuite, un nouveau capteur du même modèle s'accepte d'un geste, ou entre tout seul si vous le choisissez."),
              mark("Un capteur ne vous sert pas ? Dans ses autres actions, choisissez « Ignorer ce capteur »."),
            ],
          },
        ],
        careful: mark("Kiwibi reçoit les mesures des appareils LoRaWAN, mais ne les commande pas."),
        troubles: [
          { seen: mark("« À qualifier » n'est pas là"), answer: mark("Aucun capteur n'a encore parlé depuis la liaison. Revenez plus tard : rien n'est perdu.") },
          { seen: mark("Un capteur n'a aucune valeur lisible"), answer: mark("Son décodeur manque dans votre serveur : reprenez la première étape.") },
        ],
      },
    ],
  },
];

const cardWays: GuideWay[] = [
  {
    code: 'all',
    needs: [
      { name: mark('Une carte ESP32 avec un programme qui connaît Kiwibi'), detail: mark('Le sien, ou un programme écrit avec notre SDK') },
      { name: mark('Un câble USB qui transmet les données'), detail: mark('Certains câbles ne font que charger') },
      { name: mark('Votre Wi-Fi et son mot de passe'), detail: mark('Le réseau 2,4 GHz') },
    ],
    steps: [
      {
        code: 'network', name: mark('La mettre sur votre Wi-Fi'), scheme: 'hotspot',
        text: [
          { say: mark("Alimentez la carte. Le plus souvent, elle crée son propre Wi-Fi la première fois : connectez-y votre téléphone, et sa page de réglages s'ouvre. Choisissez votre réseau et tapez son mot de passe.") },
          { say: mark("Sa notice dit comment faire si elle s'y prend autrement.") },
        ],
        troubles: [
          { seen: mark('Elle ne trouve pas mon réseau'), answer: mark('La plupart des ESP32 ne connaissent que le Wi-Fi 2,4 GHz. Vérifiez que votre box le propose.') },
          { seen: mark("Je n'ai pas encore de programme"), answer: mark('Le SDK de Kiwibi, sur GitHub, contient des exemples prêts à essayer.') },
        ],
      },
      {
        code: 'code', name: mark('Lui donner son code'), scheme: 'code', does: 'card',
        text: [
          {
            list: [
              mark('Touchez « Ajouter ma carte », et donnez-lui un nom et un lieu. Kiwibi affiche son code de connexion.'),
              mark("Copiez ce code, et collez-le dans la page de réglages de la carte. Si cette page est ouverte sur votre téléphone, scannez plutôt le QR code."),
              mark("Enregistrez : la carte se connecte, et passe « En ligne » dans Kiwibi."),
            ],
          },
        ],
        careful: mark("Ce code n'est montré qu'une fois. Perdu, il se remplace par une nouvelle clé, depuis la fiche de l'appareil."),
        troubles: [
          { seen: mark('Elle reste hors ligne'), answer: mark("Ouvrez sa fiche : « Pourquoi hors ligne ? » dit ce que Kiwibi sait de ses essais.") },
          { seen: mark("Elle demande un identifiant et une clé"), answer: mark("Ils sont sous le QR code, dans « Saisir l'identifiant et la clé séparément ».") },
        ],
      },
    ],
  },
];

const wallWays: GuideWay[] = [
  {
    code: 'all',
    needs: [
      { name: mark('Une tablette assez récente'), detail: mark('iPad avec Safari, ou Android avec Chrome') },
      { name: mark('Son chargeur, près du mur'), detail: mark("Elle reste allumée jour et nuit") },
      { name: mark('Un support mural'), detail: mark('Facultatif') },
    ],
    steps: [
      {
        code: 'screen', name: mark("Composer l'écran"), scheme: 'wall', opens: { link: '/walls', name: mark('Ouvrir « Écrans muraux »') },
        text: [
          {
            list: [
              mark('Touchez « Ajouter un écran mural », et donnez-lui un nom, comme « Entrée ».'),
              mark("Ajoutez ce que vous voulez voir : l'heure, la météo, un lieu, une courbe, une photo. Faites glisser chaque bloc à sa place."),
              mark("Touchez « Créer l'écran »."),
            ],
          },
        ],
        careful: mark('Toute personne devant la tablette voit ce qui est dessus. Les boutons de commande sont éteints au départ.'),
        troubles: [{ seen: mark("Je ne vois pas « Écrans muraux »"), answer: mark('Seuls les administrateurs peuvent en créer.') }],
      },
      {
        code: 'tablet', name: mark('Relier la tablette'), scheme: 'tablet',
        text: [
          { say: mark("Kiwibi affiche un code et un QR code. Il ne sert qu'une fois, pendant 15 minutes.") },
          {
            list: [
              mark("Sur un iPad, ouvrez Safari à l'adresse de votre Kiwibi, suivie de « /wall ». Touchez « Partager », puis « Sur l'écran d'accueil ». Ouvrez la nouvelle icône, et tapez le code dedans."),
              mark("Sur Android, scannez le QR code. Dans le menu « ⋮ », choisissez « Installer l'application », puis ouvrez la nouvelle icône."),
            ],
          },
        ],
        careful: mark("Sur un iPad, tapez le code dans l'icône, pas dans Safari : sinon, il faudra recommencer avec un nouveau code."),
        troubles: [
          { seen: mark('Le code est refusé'), answer: mark("Il a déjà servi, ou ses 15 minutes sont passées. « Relier une tablette », dans la liste des écrans, en donne un autre.") },
        ],
      },
      {
        code: 'awake', name: mark('La garder allumée'),
        text: [
          {
            list: [
              mark('Dans les réglages de la tablette, mettez la mise en veille sur « Jamais ».'),
              mark("Pour que personne n'en sorte : « Accès guidé » sur iPad (Réglages, Accessibilité), ou l'épinglage d'application sur Android (Réglages, Sécurité)."),
              mark('Dans Kiwibi, réglez le mode nuit de cet écran : il se met en sombre aux heures choisies.'),
            ],
          },
        ],
        troubles: [{ seen: mark('La tablette est perdue ou volée'), answer: mark("Dans « Écrans muraux », coupez son accès. Rien d'autre de votre compte n'était ouvert depuis elle.") }],
      },
    ],
  },
];

export const guides: Guide[] = [
  {
    code: 'zigbee', name: mark('Ampoule, prise ou capteur Zigbee'), scheme: 'zigbee', film: 27, ways: zigbeeWays,
    intro: mark("Un appareil Zigbee ne connaît pas le Wi-Fi. Une petite antenne l'écoute, et un petit ordinateur toujours allumé transmet à Kiwibi. Le programme qui fait ce travail s'appelle Zigbee2MQTT."),
    question: mark('Avez-vous déjà Zigbee2MQTT ?'),
    unsure: [
      { seen: mark("Ce nom ne me dit rien, et je n'ai pas d'antenne Zigbee"), answer: mark('Répondez « Non ».') },
      { seen: mark("J'ai Home Assistant"), answer: mark('Regardez dans ses modules complémentaires. Si « Zigbee2MQTT » y est, répondez « Oui, avec Home Assistant ».') },
      { seen: mark("J'ai une boîte de marque (Philips Hue, IKEA…)"), answer: mark("Ce n'est pas Zigbee2MQTT. Répondez « Non » : vos ampoules devront quitter cette boîte pour rejoindre votre antenne.") },
    ],
  },
  {
    code: 'plug', name: mark('Prise Wi-Fi Shelly ou Tasmota'), scheme: 'plug', film: 29, ways: plugWays,
    intro: mark("La prise est sur votre Wi-Fi, et parle directement à Kiwibi par une liaison chiffrée. Rien d'autre à acheter, rien à ouvrir sur votre box."),
    question: mark('Quelle prise avez-vous ?'),
    unsure: [
      { seen: mark('« Shelly » est écrit dessus'), answer: mark('Répondez « Une Shelly ».') },
      { seen: mark('Une autre marque, avec sa propre application'), answer: mark("Elle ne parle sans doute qu'à cette application. Si sa boîte dit « Zigbee », suivez plutôt le guide Zigbee.") },
    ],
  },
  {
    code: 'sensor', name: mark('Capteur Wi-Fi du commerce'), scheme: 'wifi', ways: sensorWays,
    intro: mark('Le capteur est sur votre Wi-Fi, et envoie ses mesures directement à Kiwibi. Vous lui donnez un accès, puis vous dites une seule fois ce que ses valeurs veulent dire.'),
    question: mark('Comment envoie-t-il ses mesures ?'),
    unsure: [
      { seen: mark('Sa notice parle de MQTT'), answer: mark('Répondez « En MQTT ».') },
      { seen: mark("C'est moi qui écris le programme"), answer: mark('Répondez « À une adresse web » : une seule ligne suffit pour envoyer une mesure.') },
      { seen: mark("Elle ne parle ni de l'un ni de l'autre"), answer: mark("Il n'envoie sans doute qu'à l'application de sa marque. Cherchez-le dans les appareils compatibles, en haut de l'Aide.") },
    ],
  },
  {
    code: 'lorawan', name: mark('Capteurs LoRaWAN'), scheme: 'lorawan', film: 29, ways: relayWays,
    intro: mark("Vos capteurs LoRaWAN parlent de loin, par radio, à un serveur : ChirpStack, Actility ou The Things Stack. Ce serveur transmet leurs mesures à Kiwibi. Il se relie une seule fois, et ses capteurs arrivent ensuite tout seuls."),
  },
  {
    code: 'card', name: mark('Carte ESP32 avec Kiwibi'), scheme: 'wifi', film: 23, ways: cardWays,
    intro: mark("Une carte ESP32 mesure ou commande quelque chose, et parle à Kiwibi par votre Wi-Fi. Elle se présente toute seule : ses mesures et ses réglages apparaissent sans rien à décrire."),
  },
  {
    code: 'machine', name: mark('Machine Modbus'), scheme: 'computer', film: 23, ways: machineWays,
    intro: mark("Chambre froide, pompe, compteur, onduleur : beaucoup de machines parlent Modbus. Un petit ordinateur branché à côté lit leurs valeurs et les envoie à Kiwibi. Si vous le permettez, il peut aussi changer leurs réglages."),
    question: ready, unsure: readyUnsure,
  },
  {
    code: 'camera', name: mark('Caméra IP'), scheme: 'camera', film: 27, ways: cameraWays,
    intro: mark("Quelqu'un passe devant la caméra, et sa photo arrive dans Kiwibi. La caméra ne sait pas parler à Kiwibi toute seule : un petit ordinateur, chez vous, la regarde et envoie les photos."),
    question: ready, unsure: readyUnsure,
  },
  {
    code: 'wall', name: mark('Tablette au mur'), scheme: 'wall', film: 23, ways: wallWays,
    end: '/walls',
    intro: mark("La tablette montre un tableau de bord que vous composez. Elle a son propre accès : depuis elle, rien d'autre de votre compte ne s'ouvre."),
  },
  {
    code: 'computer', name: mark('Petit ordinateur (Raspberry Pi)'), scheme: 'hub', film: 28, ways: piWays,
    end: '/help',
    intro: mark("Certains appareils ne savent pas parler à Kiwibi tout seuls : les ampoules Zigbee, les caméras, les machines Modbus. Un petit ordinateur, toujours allumé chez vous, fait le lien. Il se prépare une seule fois, sans écran ni clavier."),
  },
];

/** Le matériel, dans l'ordre de la page. */
export const guideCards: GuideCard[] = [
  {
    code: 'zigbee', icon: 'bi-lightbulb', color: 'camera', name: mark('Ampoule, prise ou capteur Zigbee'), detail: mark('Philips Hue, IKEA, NOUS, SONOFF…'),
    words: mark('Lampe, lumière, antenne, interrupteur, Zigbee2MQTT, Home Assistant'),
  },
  {
    code: 'plug', icon: 'bi-plug', color: 'display', name: mark('Prise Wi-Fi Shelly ou Tasmota'), detail: mark('Elle se relie seule, sans autre matériel'),
    words: mark('Consommation, courant, MQTT'),
  },
  {
    code: 'sensor', icon: 'bi-thermometer-half', color: 'humidity', name: mark('Capteur Wi-Fi du commerce'), detail: mark('Il envoie en MQTT, ou à une adresse web (HTTPS)'),
    words: mark('Température, humidité, sonde, Shelly, Tasmota, HTTP, webhook, script'),
  },
  {
    code: 'lorawan', icon: 'bi-broadcast-pin', color: 'gateway', name: mark('Capteurs LoRaWAN'), detail: mark('ChirpStack, Actility, The Things Stack'),
    words: mark('LoRa, radio longue distance, antenne, DevEUI, TTN, ThingPark'),
  },
  {
    code: 'card', icon: 'bi-cpu', color: 'other', name: mark('Carte ESP32 avec Kiwibi'), detail: mark('Code de connexion et QR code'),
    words: mark('Arduino, électronique, programme, SDK, montre, compagnon'),
  },
  {
    code: 'machine', icon: 'bi-gear-wide-connected', color: 'heat', name: mark('Machine Modbus'), detail: mark('Chambre froide, pompe, compteur, onduleur'),
    words: mark('RS485, industrie, automate, registre, chaudière, énergie'),
  },
  {
    code: 'camera', icon: 'bi-camera-video', color: 'switch', name: mark('Caméra IP'), detail: mark('Photos à chaque passage, direct à la demande'),
    words: mark('Vidéo, surveillance, Reolink, ONVIF'),
  },
  {
    code: 'wall', icon: 'bi-tablet-landscape', color: 'temperature', name: mark('Tablette au mur'), detail: mark("Un écran toujours allumé dans l'entrée"),
    words: mark('iPad, Android, écran mural'),
  },
  {
    code: 'computer', icon: 'bi-pc-display-horizontal', color: 'other', name: mark('Petit ordinateur (Raspberry Pi)'), detail: mark("À préparer une fois, pour le Zigbee, une caméra ou une machine"),
    words: mark('Docker, Linux, passerelle, boîtier, carte mémoire'),
  },
];

/** Où la personne s'est arrêtée dans un guide, gardé dans ce navigateur. */
export const readProgress = (guide: string): { way: string; step: number } | null => {
  const [way, step] = readChoice(`guide-${guide}`)?.split(' ') ?? [];
  return way && Number(step) > 0 ? { way, step: Number(step) } : null;
};

export const saveProgress = (guide: string, way: string, step: number): void => saveChoice(`guide-${guide}`, `${way} ${step}`);
