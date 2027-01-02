# Relier une caméra IP

Une caméra du commerce peut envoyer ses photos à Kiwibi : quelqu'un passe devant elle, la photo arrive sur votre téléphone.

Elle ne sait pas parler à Kiwibi toute seule. Un petit programme, la **passerelle**, fait le lien. Il tourne chez vous, sur un Raspberry Pi ou un ordinateur allumé en permanence.

```mermaid
flowchart LR
  camera["Caméra"] -- "vidéo et détections" --> gateway["Passerelle<br/>(Raspberry Pi)"]
  gateway -- "photos, liaison chiffrée" --> kiwibi["Kiwibi"]
```

**La vidéo reste chez vous** : seules des photos partent vers Kiwibi, sauf si vous allumez le direct. La passerelle n'ouvre aucun port sur Internet.

> **Le plus simple** : dans Kiwibi, ouvrez **Aide**, puis **Caméra IP**. Le guide vous mène pas à pas, avec chaque commande à copier. Cette page donne tous les détails.

## Ce qu'il faut

- Une caméra qui propose **ONVIF** et **RTSP**, deux langages communs à beaucoup de caméras. La passerelle a été essayée avec une **Reolink E1 Pro**. Une autre marque demandera peut-être un réglage de plus (voir plus bas).
- Un **Raspberry Pi 64 bits** (Pi 4 ou plus récent), ou un ordinateur, avec [Docker](https://docs.docker.com/engine/install/).
- La caméra et la passerelle sur le même réseau.

## 1. Préparer la caméra

Installez d'abord la caméra avec l'application de sa marque.

1. Donnez-lui un **mot de passe** qui ne sert à rien d'autre.
2. Activez **RTSP** et **ONVIF**. Dans l'application Reolink : roue dentée, **Plus de fonctions**, **Réglages réseau avancés**, **Réglages du serveur**.
3. Dans votre box, **réservez son adresse** (rubrique DHCP, « bail statique »). Sans cela, elle peut changer et la passerelle ne la trouve plus.

Notez l'adresse, par exemple `192.168.1.50`.

## 2. Créer l'appareil dans Kiwibi

1. Dans **Appareils**, choisissez **Ajouter un appareil**.
2. Donnez-lui un nom, « Caméra de l'entrée », et son lieu.
3. Copiez le **code de connexion**. Il n'est montré qu'une fois ; perdu, il se remplace par **Changer la clé**, dans **Autres actions** de l'appareil.

## 3. Préparer la passerelle

Sur le Raspberry Pi :

```
mkdir -p ~/passerelle
cd ~/passerelle
U=https://raw.githubusercontent.com/Stan92/kiwibi/main
curl -fsSL $U/deploy/gateway/compose.yaml -o compose.yaml
curl -fsSL $U/deploy/gateway/.env.example -o .env
chmod 600 .env
nano .env
```

Remplissez les valeurs, en gardant les apostrophes :

| Réglage | Ce qu'il faut mettre |
|---|---|
| `CAMERA_ADDRESS` | l'adresse de la caméra |
| `CAMERA_USER` | son compte, souvent `admin` |
| `CAMERA_PASSWORD` | son mot de passe |
| `KIWIBI_CODE` | le code de connexion, qui commence par `mqtts://` |

Dans `nano`, Ctrl+O puis Entrée enregistre, Ctrl+X quitte.

> Ce fichier contient le mot de passe de la caméra et la clé de l'appareil : ne le partagez pas.

## 4. Lancer

```
docker compose up -d
docker compose logs -f
```

Au démarrage, un Raspberry Pi peut dire **Your kernel does not support memory limit capabilities** : c'est sans gravité, la passerelle marche sans cette limite.

Trois lignes disent que tout va bien : **Relié à Kiwibi**, **La caméra annonce ses événements** et **Vidéo de la caméra reçue**. Ctrl+C quitte le journal sans arrêter la passerelle. Elle repart seule quand le Raspberry Pi redémarre.

Dans Kiwibi, l'appareil passe **en ligne**.

## 5. Essayer

Sur la fiche de l'appareil, choisissez **Prendre une photo** : elle arrive dans **Photos**. Passez ensuite devant la caméra.

| Réglage | Ce qu'il fait |
|---|---|
| **Photos envoyées** | **Personne détectée** (au départ), **Tout mouvement** ou **Aucune** |
| **Temps minimal entre deux photos** | Évite les rafales : de 5 à 600 secondes |

- C'est la caméra qui reconnaît une personne, et elle peut se tromper.
- La passerelle choisit la meilleure image du passage : la photo peut arriver quelques secondes après.
- Avec **Aucune**, une personne est toujours signalée, sans photo.
- Pour être prévenu, ajoutez une règle d'alerte : **Quelque chose arrive**, puis **Personne détectée**.
- Les détections sont confidentielles au départ : Kiwa ne les lit pas, sauf si vous le permettez dans l'onglet **Description**.

> Prévenez les personnes filmées, et ne filmez ni la rue ni les voisins : des règles s'appliquent selon le pays.

## 6. Voir en direct

Si votre Kiwibi propose le direct, la fiche de la caméra a un onglet **Direct**. Il est éteint au départ.

1. Un administrateur du lieu choisit **Allumer le direct** et confirme avec son mot de passe.
2. Toute personne qui a accès à ce lieu peut alors choisir **Voir le direct**.

| Bouton | Ce qu'il fait |
|---|---|
| **Fluide** | Image plus petite, pour le téléphone et les réseaux lents |
| **Haute définition** | L'image complète ; préférez le Wi-Fi |
| **Photo** | Prend une photo, rangée dans **Photos** (administrateurs) |
| **Plein écran**, **Arrêter** | |

- **Rien n'est enregistré**, et rien ne part de chez vous tant que personne ne regarde. Il n'y a pas de son.
- Vous voyez combien de personnes regardent, et le **Journal** note chaque ouverture : qui, quand, combien de temps.
- Au bout de 5 minutes, Kiwibi demande si vous regardez toujours. Une séance dure 30 minutes au plus ; il suffit de la relancer.
- La vidéo est chiffrée entre chez vous et le serveur, puis entre le serveur et votre écran. Le serveur, lui, la voit passer.
- Il faut la passerelle 1.1.0 ou plus récente (voir juste après).

Vous hébergez Kiwibi vous-même ? L'installation du serveur vidéo est décrite dans [deploy/README.md](https://github.com/Stan92/kiwibi/blob/main/deploy/README.md), « Direct des caméras ».

## 7. La mettre en pause

Pour que la caméra ne note rien quand vous êtes chez vous, ou à certaines heures, choisissez **Régler** dans l'encadré de surveillance de sa fiche (administrateurs). Cela vaut pour toute caméra, pas seulement une caméra IP.

1. **Elle surveille toujours en mode** : Absent, Vacances, Nuit. Le mode l'emporte sur les heures : en partant, vous la remettez en surveillance. Ce choix n'apparaît que si le lieu se sert des modes de la maison.
2. **Le reste du temps** : elle surveille, elle est en pause, ou elle est **en pause à certaines heures**.
3. Pour des heures, choisissez les jours, le début et la fin. Une plage peut finir le lendemain ; vous pouvez en ajouter jusqu'à six.
4. **Quand vous partez, elle reprend** : 2 minutes après au départ, le temps de sortir sans être photographié.

En pause :

- Kiwibi ne garde ni mouvement, ni personne, ni leurs photos, et aucune alerte ni aucun scénario ne part ;
- une photo demandée et le direct restent possibles ;
- la caméra, elle, n'est pas éteinte : ses photos arrivent encore au serveur, qui les jette sans les garder.

Le **Journal** note chaque pause et chaque reprise.

## Mettre à jour

```
cd ~/passerelle
docker compose pull
docker compose up -d
```

## Si cela ne marche pas

| Dans le journal | À vérifier |
|---|---|
| **laissée de côté** | Un réglage manque dans `.env` ; la ligne dit lequel. |
| **Liaison avec Kiwibi impossible** | Le code de connexion, ou l'accès à Internet. |
| **Événements de la caméra indisponibles** | L'adresse et le mot de passe de la caméra, et ONVIF activé. |
| **Vidéo de la caméra illisible** | RTSP activé, et le mot de passe. |

Après un changement dans `.env`, relancez `docker compose up -d`.

**L'image est inversée, comme dans un miroir ?** Cela se règle dans l'application de la caméra, avec ses réglages d'affichage : la passerelle transmet l'image telle qu'elle la reçoit.

**Une seule passerelle par appareil** : avant d'en lancer une ailleurs avec le même code, arrêtez la première avec `docker compose down`.

## Une caméra d'une autre marque

Si l'image n'arrive pas, le chemin de sa vidéo est sans doute différent de celui de Reolink. Cherchez dans sa notice l'adresse RTSP du flux léger (« substream »), puis ajoutez son chemin dans `compose.yaml`, sous `environment` :

```yaml
      Kiwibi__Cameras__0__VideoPath: chemin/du/flux
```

Les ports se règlent dans `.env` : `CAMERA_ONVIF_PORT` (8000 au départ) et `CAMERA_RTSP_PORT` (554).

## Ensuite

- La fiche d'un appareil
- Les alertes
- Pourquoi ma carte est hors ligne ?
