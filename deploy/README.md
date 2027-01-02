# Mettre Kiwibi en ligne

Sur un serveur Linux avec Docker. Deux façons de servir les pages en HTTPS :

- **serveur partagé**, où nginx sert déjà d'autres sites : le nginx de la machine et certbot (section 3) ;
- **serveur réservé à Kiwibi**, sans aucun serveur web : le proxy en conteneur, Caddy, qui obtient et renouvelle seul les certificats (section 3 bis).

GitHub Actions essaie chaque changement de `main`, fabrique l'image, puis demande au serveur de se mettre à jour. Tant que `DEPLOY_HOST` n'est pas réglé dans GitHub, rien n'est déployé.

Exemples à remplacer partout : `app.example.com` pour l'application, `mqtt.example.com` pour les cartes.

## 1. Noms et pare-feu

- Les deux noms mènent à l'adresse du serveur (enregistrements A, et AAAA s'il a une adresse IPv6).
- Ouvrir le port TCP 8883 : les cartes s'y connectent directement, en chiffré. Les ports 80 et 443 servent les pages (nginx ou le proxy en conteneur) ; aucun autre port de Kiwibi n'est ouvert sur Internet, sauf les deux du direct des caméras si vous l'installez (section « Direct des caméras »).

## 2. Utilisateur et dossier

```
sudo adduser --system --group --shell /bin/bash --home /opt/kiwibi kiwibi
sudo usermod -aG docker kiwibi
sudo usermod -p '*' kiwibi
```

La dernière ligne ne crée pas de mot de passe : sans elle, SSH peut considérer le compte comme verrouillé et refuser sa clé.

Un membre du groupe `docker` a tous les pouvoirs sur le serveur : cet utilisateur n'a pas de mot de passe, et sa clé SSH ne lance que `deploy.sh`.

Copier dans `/opt/kiwibi` : `compose.infrastructure.yaml`, `compose.production.yaml`, le dossier `docker/`, `deploy/deploy.sh` et `deploy/backup.sh` (et `deploy/Caddyfile` pour le proxy en conteneur). Copier `deploy/production.env.example` sous le nom `.env` et le remplir. Puis :

```
sudo chown -R kiwibi:kiwibi /opt/kiwibi
sudo chmod 700 /opt/kiwibi/deploy.sh /opt/kiwibi/backup.sh
sudo chmod 600 /opt/kiwibi/.env
```

Si ces fichiers changent dans le dépôt, les copier à nouveau : la mise à jour automatique ne remplace que l'image.

## 3. nginx (serveur partagé)

Copier `deploy/nginx.conf` dans `/etc/nginx/sites-available/app.example.com`, y mettre le vrai nom, l'activer, puis demander le certificat :

```
sudo ln -s /etc/nginx/sites-available/app.example.com /etc/nginx/sites-enabled/
sudo nginx -t && sudo systemctl reload nginx
sudo certbot --nginx -d app.example.com
```

## 3 bis. Proxy en conteneur (serveur réservé à Kiwibi)

> **Seulement sur un serveur où rien n'écoute sur les ports 80 et 443.** Sur un serveur qui a déjà nginx, Apache ou un autre proxy (comme celui des sections précédentes), ne pas l'allumer : il ne pourrait pas démarrer, ou prendrait la place des autres sites. Pour vérifier : `sudo ss -ltnp '( sport = :80 or sport = :443 )'` ne doit rien afficher.

Le service `proxy` de `compose.production.yaml` (image officielle Caddy) fait ce que font les trois fichiers `deploy/nginx*.conf` : mêmes adresses, mêmes tailles d'envoi (5 Mo pour Kiwibi, 1 Mo pour l'administration et le bac à sable), adresses `/internal/` refusées, liaison en direct (WebSocket), Grafana sous `/grafana/` de l'administration avec la même vérification (super administrateurs seulement, `X-WEBAUTH-USER` toujours remplacé). Il demande les certificats à Let's Encrypt au premier démarrage et les renouvelle seul ; il les garde dans le volume `proxy-data`. Il n'écrit aucun journal des visites.

1. Copier `deploy/Caddyfile` dans `/opt/kiwibi` (il n'y a rien à y changer).
2. Dans `.env` : `COMPOSE_PROFILES=proxy` (avec le compte de démonstration : `COMPOSE_PROFILES=demo,proxy`). Les adresses viennent de `KIWIBI_PUBLIC_URL`, `KIWIBI_ADMIN_PUBLIC_URL` et `KIWIBI_SANDBOX_PUBLIC_URL`, sans « / » final. Vider la ligne d'un service qu'on n'installe pas : sinon Caddy redemande sans fin un certificat pour un nom qui ne mène nulle part.
3. Les noms (Kiwibi, administration, bac à sable) mènent déjà au serveur, et les ports 80 et 443 sont ouverts : Let's Encrypt vérifie par là que le nom est à vous.

Il démarre avec Kiwibi, à la première mise en ligne. `deploy.sh` refuse de continuer si le proxy ne tourne pas encore et que les ports 80 ou 443 sont pris ; un `docker compose up` lancé à la main ne fait pas cette vérification. Après un changement du `Caddyfile` : `docker compose restart proxy`.

Les cartes n'y passent pas : elles parlent directement à Mosquitto, sur le port 8883, avec son propre certificat (section « Certificat des cartes »). Le proxy ne s'en mêle pas.

## 4. Clé de déploiement

Sur un poste de confiance : `ssh-keygen -t ed25519 -N "" -f kiwibi-deploy -C deploiement`. Ajouter la clé publique dans `/opt/kiwibi/.ssh/authorized_keys`, sur une seule ligne :

```
restrict,command="/opt/kiwibi/deploy.sh" ssh-ed25519 AAAA… deploiement
```

Dans GitHub, « Settings », « Secrets and variables », « Actions » :

| Sorte | Nom | Valeur |
|---|---|---|
| Secret | `DEPLOY_SSH_KEY` | le contenu du fichier `kiwibi-deploy` ; effacer ensuite ce fichier |
| Secret | `DEPLOY_KNOWN_HOSTS` | le résultat de `ssh-keyscan -t ed25519 <serveur>`, à comparer avec la clé affichée sur le serveur lui-même |
| Variable | `DEPLOY_USER` | `kiwibi` |
| Variable | `DEPLOY_PORT` | le port SSH, si ce n'est pas 22 |
| Variable | `DEPLOY_HOST` | l'adresse du serveur ; à régler en dernier, car elle active le déploiement |

## 5. Première mise en ligne

Lancer « Run workflow » dans l'onglet « Actions » de GitHub. Ensuite, s'inscrire tout de suite : avec `KIWIBI_OPEN_REGISTRATION=false`, seul le premier arrivé peut le faire.

Si la mise à jour échoue, `deploy.sh` remet la version précédente. Il ne défait pas les changements de la base : la sauvegarde faite juste avant est dans `backups/`.

## Mises à jour

Chaque envoi sur `main` met l'image à jour seule (`deploy.sh`). Les fichiers copiés à la main dans `/opt/kiwibi` ne changent pas avec elle : quand une version modifie `compose.infrastructure.yaml`, `compose.production.yaml`, `deploy/deploy.sh`, `deploy/backup.sh`, `deploy/intake-certificate.sh`, `deploy/Caddyfile` ou le dossier `docker/`, les recopier, puis redémarrer le service concerné. Pour savoir lesquels ont changé depuis la version en place :

```
git diff --stat <ancienne-version> <nouvelle-version> -- compose.*.yaml deploy/*.sh deploy/Caddyfile docker/
```

Exemple : après un changement de `docker/mosquitto/mosquitto.conf`, `docker compose restart mosquitto` (les cartes se reconnectent seules en quelques secondes).

## Administration

L'administration (`admin.example.com`) est une image à part, `…/kiwibi-admin`. GitHub Actions ne refait et ne met en ligne que ce que touchent les fichiers changés : une modification de l'administration ne redémarre pas Kiwibi, et l'inverse. Le code commun (`Kiwibi.Core`, `Kiwibi.Application`, styles et morceaux communs du front) met les deux à jour, Kiwibi d'abord.

Avant sa première mise en ligne :

1. Dans `.env` : `KIWIBI_ADMIN_IMAGE` (l'image de Kiwibi suivie de `-admin`), `KIWIBI_ADMIN_VERSION=aucune`, `KIWIBI_ADMIN_PUBLIC_URL`, `KIWIBI_ADMIN_DB_PASSWORD` (`openssl rand -hex 32`) et `KIWIBI_ADMIN_FIRST` (l'adresse du premier super administrateur ; il reçoit son lien par e-mail).
2. Recopier `compose.production.yaml` et `deploy.sh`.
3. nginx : `deploy/nginx-admin.conf`, comme pour Kiwibi, puis `certbot --nginx -d admin.example.com`. Avec le proxy en conteneur : rien à faire, sinon `docker compose restart proxy` s'il tournait avant que `KIWIBI_ADMIN_PUBLIC_URL` soit réglé.

### Page d'état publique (facultative)

`status.example.com` dit à tous, sans connexion, si Kiwibi marche : les services en ce moment, leurs 90 derniers jours, et les annonces « Incident » et « Maintenance » de l'administration. L'administration la sert, sous `/status/` : elle reste debout quand Kiwibi s'arrête, mais tombe avec le serveur entier.

1. Le nom mène au serveur. Dans `.env` : `KIWIBI_STATUS_URL=https://status.example.com`, puis `docker compose up -d kiwibi` : Kiwibi en montre le lien.
2. nginx : `deploy/nginx-status.conf`, comme pour Kiwibi, puis `certbot --nginx -d status.example.com`. Avec le proxy en conteneur : recopier `Caddyfile` et `compose.production.yaml`, puis `docker compose up -d proxy`.

Les seuils (réponse lente, panne) se règlent dans « Paramètres » de l'administration.

Kiwibi donne au démarrage son mot de passe au rôle `kiwibi_admin` de la base : il doit avoir été mis à jour après le changement du `.env`. L'administration n'a aucun droit sur les tables des clients.

Accès perdu, ou e-mails pas réglés : `docker compose exec admin dotnet Kiwibi.Admin.dll lien <adresse> [nom]` écrit un lien valable 24 heures (s'il n'y a aucun super administrateur, la personne le devient).

## Bac à sable

Le bac à sable (`sandbox.example.com`) est une troisième image, `…/kiwibi-sandbox`. Un visiteur y ouvre un espace d'essai de 24 heures, avec quatre cartes virtuelles et « Ma carte » (son propre programme). Il parle à Kiwibi (`http://kiwibi:8080/internal/…`) et à Mosquitto (port interne 1883) par le réseau des conteneurs.

Avant sa première mise en ligne :

1. Dans `.env` : `KIWIBI_SANDBOX_IMAGE` (l'image de Kiwibi suivie de `-sandbox`), `KIWIBI_SANDBOX_VERSION=aucune`, `KIWIBI_SANDBOX_PUBLIC_URL`, `KIWIBI_SANDBOX_SECRET` et `KIWIBI_SANDBOX_DB_PASSWORD` (`openssl rand -hex 32` pour chacun).
2. Recopier `compose.production.yaml` et `deploy.sh`, puis redémarrer Kiwibi (`docker compose up -d kiwibi`) : il donne son mot de passe au rôle `kiwibi_sandbox` de la base et ouvre son adresse interne.
3. nginx : `deploy/nginx-sandbox.conf`, comme pour Kiwibi, puis `certbot --nginx -d sandbox.example.com`. Avec le proxy en conteneur : `docker compose restart proxy` s'il tournait avant que `KIWIBI_SANDBOX_PUBLIC_URL` soit réglé.
4. Dans GitHub (Settings, Environments, `production`), la variable `DEPLOY_SANDBOX` à `true` : sans elle, l'image est fabriquée mais pas mise en ligne.

Les limites (espaces ouverts, questions à Kiwa) se règlent dans « Paramètres » de l'administration ; Kiwa n'y répond qu'avec `KIWIBI_INTERNAL_SECRET` et une clé d'IA dans l'administration.

## Surveillance

Grafana est servi sous `https://admin.example.com/grafana/`, pour les super administrateurs de l'administration seulement : nginx (ou le proxy en conteneur) demande à l'administration, avant chaque page, si la personne est connectée (double authentification comprise) et super administratrice, puis passe son adresse à Grafana (mode « auth proxy »), qui crée son compte à la première visite, avec le rôle Admin. Aucun compte à créer à la main, aucun second mot de passe. Blocs `location /grafana/` de `nginx-admin.conf` (bloc `handle /grafana/*` du `Caddyfile`) ; `KIWIBI_ADMIN_GRAFANA_URL=https://admin.example.com/grafana/` dans `.env` fait paraître le bouton « Ouvrir Grafana » sur le tableau de bord. Grafana envoie ses e-mails par le même serveur SMTP que Kiwibi (`SMTP_*`), avec la même règle, jamais en clair : port 465, chiffré dès le départ ; tout autre port, STARTTLS exigé.

En secours, depuis un poste : `ssh -L 3005:127.0.0.1:3005 <utilisateur>@<serveur>`, puis http://localhost:3005/grafana/, utilisateur `admin` (Grafana peut renvoyer vers son adresse publique après la connexion).

`/api/health/ready` répond `Healthy` si la base, Mosquitto et Redis répondent, `Degraded` s'il ne manque que Redis, sinon une erreur 503. Grafana s'arrête en même temps que le serveur : pour être prévenu d'une panne complète, faire surveiller cette adresse par un service extérieur.

## Sauvegardes

Tous les jours à 3 h, dans `crontab -e -u kiwibi` :

```
0 3 * * * /opt/kiwibi/backup.sh >/dev/null
```

Chaque essai, réussi ou non, est noté dans la base (une date et des tailles) : l'administration le montre dans « État du service » et écrit aux super administrateurs si la dernière sauvegarde réussie date de plus de 26 heures.

`backup.sh` garde la base (`kiwibi.dump`) et, dans `files.tar.gz`, les clés de chiffrement de Kiwibi (volume `keys` : photos, accès des cartes, clés d'IA des comptes), celles de l'administration si elle est installée (volume `admin-keys` : sa clé d'IA), les accès des cartes à Mosquitto (volume `mosquitto`) et le certificat des cartes. Elles sont gardées `KIWIBI_BACKUP_DAYS` jours (dans `.env`, ou dans l'environnement ; 14 sinon).

Ne sont pas sauvegardés : les clés du bac à sable (seulement des liens et des cookies de 24 heures), la base des adresses IP et le modèle d'analyse des photos (retéléchargés seuls), les journaux et mesures de la surveillance, les certificats du proxy en conteneur (redemandés seuls).

Elles sont sur le même serveur : en copier régulièrement ailleurs. Elles contiennent les clés de chiffrement, donc de quoi tout lire.

Pour restaurer, dans `/opt/kiwibi`, avec le même `.env`. `--profile '*'` arrête aussi l'administration, le bac à sable et les autres services à profil : sans lui, `docker compose down` les laisse tourner, et le réseau ne peut pas être retiré (essayé avec Docker Compose 5.7).

```
docker compose --profile '*' down
docker volume rm kiwibi_postgres kiwibi_keys kiwibi_mosquitto kiwibi_admin-keys
docker compose up -d --wait postgres
docker compose exec -T postgres pg_restore -U kiwibi -d kiwibi < backups/<date>/kiwibi.dump
docker compose --profile admin create
docker run --rm -i -v kiwibi_keys:/to/keys -v kiwibi_admin-keys:/to/admin-keys -v kiwibi_mosquitto:/to/mosquitto \
  -v "$PWD/docker/mosquitto/certificates:/to/certificates" kiwibi-postgres:18 tar -C /to -xzp < backups/<date>/files.tar.gz
docker compose up -d --wait
docker compose --profile admin up -d --wait admin
docker compose --profile sandbox up -d --wait sandbox
```

Sans administration : retirer `kiwibi_admin-keys` de `docker volume rm`, `--profile admin` de `docker compose create`, `-v kiwibi_admin-keys:/to/admin-keys` de `docker run`, et sauter la ligne `--profile admin up`. Sans bac à sable : sauter la dernière ligne. Le compte de démonstration et le proxy en conteneur, allumés par `COMPOSE_PROFILES`, repartent avec `docker compose up`.

## Certificat des cartes

Mosquitto a son propre certificat, créé au premier démarrage par `docker/mosquitto/certificates.sh` et signé par une autorité privée (`ca.crt`) que Kiwibi glisse dans le code de connexion de chaque carte. Ni nginx ni le proxy en conteneur ne s'en occupent, et il n'a pas à être renouvelé (10 ans).

Pour un certificat public à la place (Let's Encrypt…), avant le premier démarrage : déposer `server.crt` (chaîne complète) et `server.key` (lisible par l'utilisateur 1883) dans `docker/mosquitto/certificates/`, sans `ca.crt`, et ajouter `KIWIBI_DEVICE_CERTIFICATE=` (vide) à `.env`. Le renouveler, puis `docker compose restart mosquitto`, reste à faire soi-même. Une carte déjà reliée avec l'autorité privée ne reconnaît pas un certificat public : il faut lui redonner une clé.

## Fond de carte

Les cartes de Kiwibi et de l'administration affichent des tuiles. Les serveurs d'OpenStreetMap sont financés par des dons et bloquent sans prévenir un usage intensif, dont un site commercial : prenez un fournisseur de tuiles. `MAP_TILE_URL` et `MAP_ATTRIBUTION`, dans `.env`, en donnent l'adresse et la mention des auteurs (obligatoires, voir `production.env.example`). L'autorisation du navigateur (CSP) se déduit seule de l'adresse.

Avec Stadia Maps : dans son tableau de bord, « Manage Properties », puis « Authentication Configuration », autorisez le domaine de Kiwibi et celui de l'administration ; aucune clé n'apparaît alors dans l'adresse. L'offre gratuite interdit l'usage commercial. `{r}` donne des tuiles nettes sur les écrans haute densité ; Leaflet le remplace seul. Kiwibi envoie `Referrer-Policy: strict-origin-when-cross-origin` : ne pas le durcir, les fournisseurs reconnaissent le site à son origine.

## Second avis sur les photos

L'IA d'une caméra voit parfois quelqu'un dans une pièce vide. Kiwibi regarde donc lui-même chaque photo annoncée comme « personne » et lui donne son propre score, affiché à côté de celui de la carte. Au départ, il ne fait qu'observer. Une fois un seuil choisi d'après ces scores, une photo notée en dessous devient un simple mouvement et aucune alerte « personne » ne part. Il télécharge pour cela, une seule fois, le modèle gratuit YOLOX-S (36 Mo, licence Apache 2.0) dans le volume `models`, et vérifie son empreinte avant de s'en servir. Tout est calculé sur le serveur, sans carte graphique ; aucune photo n'en sort. Pour s'en passer : `Kiwibi__Vision__Directory=` (vide) dans `compose.production.yaml`. Le seuil se règle par `VISION_PERSON_SCORE` dans `.env` (sur 100 ; 0, la valeur de départ : observer sans rien changer).

## Direct des caméras

Facultatif. Une caméra reliée par la passerelle (`deploy/gateway/`) peut alors être regardée en direct dans Kiwibi. La passerelle envoie la vidéo, chiffrée, au serveur vidéo [MediaMTX](https://github.com/bluenviron/mediamtx) ; le navigateur la lit par WebRTC, chiffré aussi. Rien n'est enregistré, et rien ne part de chez la personne tant que personne ne regarde. Kiwibi répond à MediaMTX, à chaque fois, qui peut envoyer ou regarder ; ses codes sont tirés au hasard et ne valent que le temps d'une séance (30 minutes).

1. Ouvrir les ports 8322 (TCP : les passerelles) et 8189 (UDP et TCP : les navigateurs).
2. Copier `docker/video/` et les fichiers `compose` à jour dans `/opt/kiwibi`.
3. Dans `.env` : `VIDEO_PUBLIC_IP`, l'adresse IP publique du serveur (pas un nom), et `video` dans `COMPOSE_PROFILES` (séparés par des virgules : `demo,video`).
4. `docker compose up -d`.

nginx et le proxy en conteneur ne changent pas : la vidéo n'y passe pas. Une passerelle vérifie le serveur vidéo comme elle vérifie Mosquitto ; ils ont donc le même certificat, et le nom doit être le même (`mqtt.example.com`).

Le direct reste éteint pour chaque caméra tant qu'un administrateur du lieu ne l'allume pas. Limites, dans `compose.production.yaml` si besoin : `Kiwibi__Live__Minutes` (30 par séance), `Kiwibi__Live__WallMinutes` (2, sur un écran mural) et `Kiwibi__Live__WallLongest` (10 d'affilée), `Kiwibi__Live__ViewersPerCamera` (4), `Kiwibi__Live__Cameras` (10 regardées en même temps). La vidéo entre une fois par caméra et sort une fois par personne : compter environ 0,5 Mbit/s en « Fluide » et plusieurs Mbit/s en « Haute définition ». Pour s'en passer : vider `VIDEO_PUBLIC_IP` et retirer `video` de `COMPOSE_PROFILES`.

## Capteurs du commerce

Facultatif. Un capteur qui parle MQTT, ou qui sait appeler une adresse web, peut envoyer ses données à Kiwibi sans notre SDK. Il arrive par une porte à part, `…/kiwibi-intake`, jamais par Mosquitto : elle ne sait que vérifier un accès et ranger un message, tout y est chiffré, et rien ne se lit par là. Comme ces capteurs ne connaissent pas notre autorité privée, la porte a besoin d'un certificat public (Let's Encrypt, gratuit).

1. Créer le nom `capteurs.example.com` vers le serveur, et ouvrir le port 8884 (TCP).
2. Dans `.env` : `KIWIBI_INTAKE_IMAGE` (l'image de Kiwibi suivie de `-intake`), `KIWIBI_INTAKE_VERSION=aucune` et `KIWIBI_INTAKE_DB_PASSWORD` (`openssl rand -hex 32`). Laisser `KIWIBI_INTAKE_HOST` vide pour l'instant : Kiwibi ne proposera ces capteurs qu'une fois la porte ouverte.
3. Recopier `compose.production.yaml`, `deploy.sh` et `intake-certificate.sh` (`chmod +x`), puis `docker compose up -d kiwibi` : il donne son mot de passe au rôle `kiwibi_intake` de la base.
4. Le certificat, avec le nginx du serveur : `certbot certonly --nginx -d capteurs.example.com --deploy-hook /opt/kiwibi/intake-certificate.sh`. La copie est refaite à chaque renouvellement ; la porte la relit seule, sans couper les capteurs. Si `docker/intake/certificates` reste vide, lancer une fois `intake-certificate.sh /etc/letsencrypt/live/capteurs.example.com`. Avec le proxy en conteneur, rien n'est prévu : obtenir ce certificat autrement (défi DNS, par exemple) et lancer le même script.
5. Dans GitHub (Settings, Environments, `production`), la variable `DEPLOY_INTAKE` à `true`, puis lancer la mise en ligne.
6. Une fois la porte en marche : `KIWIBI_INTAKE_HOST=capteurs.example.com` dans `.env`, puis `docker compose up -d kiwibi`.

Les messages sont gardés 7 jours, 1 440 messages et 2 Mo au plus par capteur et par jour. `Kiwibi__Intake__MaxSensors` (200) limite les capteurs à qualifier d'un même compte. Pour s'en passer : vider `KIWIBI_INTAKE_HOST` et arrêter le service (`docker compose --profile intake stop intake`).

### Par HTTPS, et depuis un serveur LoRaWAN

Facultatif aussi. La porte écoute sur `127.0.0.1:8885` ; le nginx du serveur lui passe `https://capteurs.example.com`, avec le certificat de l'étape 4. Aucun port de plus à ouvrir que le 443.

1. Recopier `compose.production.yaml`, puis `docker compose up -d intake`.
2. Copier `nginx-intake.conf` dans `/etc/nginx/sites-available/`, y mettre le vrai nom, l'activer (`ln -s` vers `sites-enabled`), puis `nginx -t && systemctl reload nginx`.
3. Vérifier d'un autre ordinateur : `curl -i -X POST https://capteurs.example.com/v1/messages` répond 401.
4. `KIWIBI_INTAKE_URL=https://capteurs.example.com` dans `.env`, puis `docker compose up -d kiwibi`.

| Demande | Ce qu'elle fait |
|---|---|
| `POST /v1/messages` ou `/v1/messages/nom` | Un message : JSON, texte ou nombre, 16 Ko au plus (64 Ko pour un serveur LoRaWAN) |
| `GET /v1/k/clé?temperature=21.4` ou `POST /v1/k/clé` | Le même message, pour un appareil qui n'a qu'un champ « adresse ». La clé se crée capteur par capteur dans Kiwibi, et remplace l'identification |
| `POST /v1/batch` | Une liste de `{"topic", "id", "time", "data"}`, seul `data` étant obligatoire : 1 000 éléments et 1 Mo au plus, 10 envois par minute |

Une adresse avec clé est un secret : gardez le bloc `location /v1/k` de `nginx-intake.conf`, sans lequel nginx peut écrire la clé dans son journal d'erreurs.

Identification « Basic », ou `Authorization: Bearer nom:motdepasse`. `202` : gardé ; `200` : rien de nouveau n'est gardé, et `status` dit pourquoi (`duplicate`, `ignored`, `full`) ; `429` et `503` : à renvoyer plus tard. L'en-tête `Idempotency-Key`, ou `id` dans une liste, évite de compter deux fois un envoi refait dans les 7 jours. `time` ne remonte pas à plus de 30 jours.

Pour essayer sans matériel, un faux serveur LoRaWAN et ses trois capteurs : `dotnet run --project tools/Kiwibi.Simulator -- --lorawan NOM --key MOT_DE_PASSE --url https://capteurs.example.com --server chirpstack` (ou `actility`, `things`).

## Assistant

Il s'ouvre aux comptes dont le super administrateur a donné une clé OpenAI ou Claude, dans « Mon compte ». Les appels sont facturés à cette clé ; `AI_MONTHLY_CALLS`, dans `.env`, en limite le nombre par compte et par mois (2 000 au départ). Les modèles employés se règlent par `Kiwibi:Ai:Routes`. Les conversations sont gardées 12 mois en base (`Kiwibi:Ai:ConversationRetentionMonths`), et chacun ne voit que les siennes.

Redis garde une heure le fil des conversations en cours. S'il s'arrête, `/api/health/ready` répond `Degraded` et Kiwibi continue : l'assistant relit alors ce dont il a besoin.

Une installation faite avant l'assistant doit recevoir les deux fichiers `compose` à jour. Sans eux, Kiwibi marche, mais perd ces fils à chaque redémarrage.

Dans les espaces du bac à sable et dans le compte de démonstration (s'il n'a pas sa propre clé), Kiwa répond avec la clé de l'administration, réglée dans ses « Paramètres ». L'administration la confie à Kiwibi par le réseau des conteneurs, à chaque enregistrement et à chaque démarrage ; Kiwibi la garde chiffrée avec ses propres clés. Il faut pour cela `KIWIBI_INTERNAL_SECRET` dans `.env` (`openssl rand -hex 32`), puis redémarrer Kiwibi et l'administration. Le nombre de questions par espace et par mois se règle dans « Paramètres », carte « Bac à sable ».

## Lieu des connexions

Le journal des connexions indique d'où vient une adresse IP, à peu près. Kiwibi télécharge pour cela, une fois par mois, la base gratuite DB-IP Lite (60 Mo) dans le volume `geo`, et la remplace sans redémarrer. Aucune adresse de visiteur ne sort du serveur. Pour s'en passer : `Kiwibi__Geolocation__Url` vide. Une autre base au format MaxMind convient aussi : changer l'adresse et la mention affichée (`Kiwibi:Geolocation`).

## Compte de démonstration

Un compte pour présenter Kiwibi, avec quatre cartes virtuelles qui imitent les vraies (dossier `tools/Kiwibi.Demo/profiles`). Il est remis dans son état de départ chaque nuit à 4 h (heure de Paris), et par le bouton « Remettre à zéro » de sa fiche dans l'administration. Les cartes gardent leur identifiant et leur clé : elles n'ont jamais à être reliées de nouveau.

1. Dans `.env`, `KIWIBI_DEMO_OWNER` : une adresse qui n'a pas encore de compte. Elle reçoit une invitation pour choisir son mot de passe.
2. `KIWIBI_DEMO_SECRET` : `openssl rand -hex 32`. Le changer crée d'autres cartes.
3. Pour faire vivre les cartes : ajouter `COMPOSE_PROFILES=demo` à `.env`, puis `docker compose up -d`. Le service `demo` est ensuite mis à jour avec Kiwibi.

Le compte n'apparaît ni dans les chiffres de l'administration, ni sur sa carte, ni dans l'état du parc.
