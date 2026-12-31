<p align="center">
  <img src=".github/kiwibi.jpg" alt="Kiwibi : vos objets connectés, enfin réunis.">
</p>

<p align="center">
  🇫🇷 Français · 🇬🇧 <a href="README.en.md">English</a> · 🌐 <a href="https://kiwibi.com">kiwibi.com</a> · 📘 <a href="../../wiki">Wiki</a>
</p>

https://github.com/user-attachments/assets/a0279601-df05-4d47-9762-e0278f70b7e9

---

## Kiwibi en bref

Kiwibi relie des cartes et des capteurs (ESP32 et autres) à une application web et mobile. Leurs mesures sont rangées, affichées et surveillées ; on leur envoie des ordres de partout ; et Kiwa, un assistant, répond sur vos propres données.

Chacun crée son compte, ses lieux et ses appareils, et invite sa famille ou son équipe.

### Ce que Kiwibi sait faire

- **Tableau de bord et favoris** : l'état de la maison d'un coup d'œil, les commandes les plus utiles à portée de doigt.
- **Carte des lieux** : maison, bureau, serre, chalet… et leurs appareils.
- **Fiche de chaque appareil** : courbes, commandes (y compris pour une durée limitée), photos, journal.
- **Kiwa, l'assistant** : il répond d'après les mesures, propose des commandes et des règles, prépare un fichier Excel, vous envoie un e-mail. Avec la clé d'IA du compte (OpenAI ou Claude).
- **Alertes** : seuils, coupures, événements, états qui durent (une porte restée ouverte) ; par notification et par e-mail, avec des heures calmes.
- **Automatismes** : commandes programmées, calendrier, scénarios « si… alors ».
- **Partout** : s'installe sur un téléphone comme une application, écran mural pour une tablette, français et anglais.
- **Sécurisé** : double authentification, clés d'accès, liaison chiffrée de chaque carte, données de chaque compte cloisonnées à chaque lecture et à chaque enregistrement.
- **Ouvert** : une carte se décrit elle-même ([SDK](https://github.com/Stan92/kiwibi-esp-idf)), webhooks sortants, serveur MCP pour relier Kiwibi à une application d'IA.
- **Administration** : une application à part pour l'équipe qui exploite Kiwibi (comptes, parc, catalogue, demandes d'aide).

### Documentation

Le [wiki](../../wiki) est organisé en quatre parties, en français et en anglais :

| Partie | Pour qui |
|---|---|
| 📘 Guide fonctionnel | les personnes qui utilisent Kiwibi, et l'équipe de l'administration |
| 🏗️ Architecture | comprendre comment Kiwibi marche |
| 🛠️ Développement | travailler sur le code |
| 🚀 Installation | héberger Kiwibi sur son serveur |

Pour fabriquer une carte qui parle à Kiwibi : le SDK [kiwibi-esp-idf](https://github.com/Stan92/kiwibi-esp-idf) (ESP-IDF, avec des exemples Python, .NET et MicroPython).

### Technologies

.NET 10 (Minimal API, EF Core, SignalR) · Angular 22, Bootstrap 5 · PostgreSQL (pg_partman) · Mosquitto (MQTT chiffré) · Redis · Grafana, Loki, Prometheus · Docker.

### Le dépôt

| Dossier | Contenu |
|---|---|
| `src/Kiwibi.Core` | les règles, sans accès au réseau ni au disque |
| `src/Kiwibi.Application` | les entités, les cas d'usage, la base, la messagerie |
| `src/Kiwibi.Cloud` | Kiwibi : l'API et la liaison en direct avec les pages |
| `src/Kiwibi.Admin` | l'administration |
| `src/Kiwibi.Sandbox` | le bac à sable (cartes virtuelles pour essayer Kiwibi) |
| `web` | les fronts Angular : Kiwibi, `admin`, `sandbox` |
| `tools/Kiwibi.Simulator`, `tools/Kiwibi.Demo` | des cartes simulées, pour développer et pour les démonstrations |
| `tests/Kiwibi.Tests` | les essais .NET ; les essais de bout en bout sont dans `web/e2e` |
| `deploy`, `docker`, `compose.*.yaml` | les services et la mise en ligne |

### Démarrer sur son PC

Prérequis : SDK .NET 10, Node.js 24 et Docker.

```
docker compose -f compose.infrastructure.yaml up -d --build --wait
dotnet run --project src/Kiwibi.Cloud        # http://localhost:5140
cd web && npm install && npm start           # http://localhost:4200
```

Avant le premier lancement : un fichier `.env` (mots de passe des services), les secrets de `Kiwibi.Cloud` (`dotnet user-secrets`) et une copie de `appsettings.Development.example.json`. Le pas-à-pas est dans la partie **Développement** du wiki ; la mise en ligne sur un serveur est dans [deploy/README.md](deploy/README.md) et la partie **Installation**.

Essais : `dotnet test` (les services doivent tourner), puis `npx ng test --watch=false` et `npm run e2e` dans `web`.

## Licence

Kiwibi est sous [licence MIT](LICENSE).

---

## 🍹 Offrez-moi une Caipi

Ce projet est libre et gratuit, mais les Caipirinhas ne le sont pas !

Si vous appréciez mon travail ou si ce projet vous est utile, n'hésitez pas à m'offrir une Caipi pour soutenir son développement.

[![Offrez-moi une Caipi](https://img.shields.io/badge/🍹_Offrez--moi_une_Caipi-A3E635?style=for-the-badge)](https://ko-fi.com/stan92200)

Merci pour votre soutien et à votre santé ! 💚
