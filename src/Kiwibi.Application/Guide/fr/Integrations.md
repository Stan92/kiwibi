# Intégrations

Kiwibi peut ouvrir vos mesures à un tableur ou à un programme (**accès en lecture**), prévenir vos autres outils (n8n, Make, Zapier, Home Assistant, votre propre programme…) par des **webhooks**, et répondre aux questions d'une application d'IA comme Claude par **MCP**.

## Lire vos mesures depuis Excel, Power BI ou un programme

Un **accès en lecture** donne à votre outil une clé à lui. Il lit vos mesures, vos pannes et la liste de vos appareils, et ne peut **rien changer**. Votre classeur se remet à jour depuis votre outil, sans refaire d'export.

> Les accès se règlent dans **Intégrations** (menu, sous **Gérer**), par le **super administrateur** et les **administrateurs** (pour leurs lieux). 10 accès au plus par compte.

### Créer un accès

1. Dans **Intégrations**, carte **Accès en lecture**, choisissez **Créer un accès**.
2. Donnez-lui un **nom** (« Excel de la comptabilité »).
3. **Lieux à lire** : aucun coché = tout le compte, lieux à venir compris (super administrateur seulement).
4. **Dernier jour (facultatif)** : vide, il marche tant que vous ne le retirez pas.
5. Tapez votre mot de passe, puis **Créer**.

Kiwibi montre alors la **clé** et la marche à suivre. Gardez la clé comme un mot de passe : **elle ne sera plus montrée**. Perdue, retirez l'accès et créez-en un autre.

### Dans Excel

1. Onglet **Données**, cliquez sur **À partir du web**, et collez l'adresse donnée par Kiwibi.
2. Choisissez **De base** à gauche, et non « Anonyme ».
3. Nom d'utilisateur : `kiwibi`. Mot de passe : la clé.
4. **Se connecter**, puis **Charger**.

Pour remettre les chiffres à jour : **Actualiser**. Excel garde la clé sur votre ordinateur, pas dans le fichier : une autre personne qui ouvre le classeur voit les chiffres déjà lus, mais ne peut pas les actualiser sans la clé.

### Choisir ce qui est lu

La fenêtre donne une adresse pour les **mesures**, une pour les **pannes** et une pour les **appareils**. Vous pouvez la compléter :

| Ajout | Effet |
|---|---|
| `days=30` | Les derniers jours, aujourd'hui compris (366 au plus) |
| `from=2026-12-01&to=2026-12-31` | Une période, à la place de `days` |
| `detail=hour`, `day` ou `minute` | Une ligne par heure, par jour, ou toutes les mesures gardées (31 jours au plus) |
| `measure=temperature` | Une seule mesure |
| `device=…` | Un seul appareil, par son identifiant (`deviceId`) |
| `format=csv` ou `json` | Un tableau, ou du JSON (par défaut) |
| `decimal=comma` | « 21,5 » au lieu de « 21.5 », pour un Excel en français |

Les noms des colonnes sont en anglais et ne changent pas, quelle que soit votre langue.

### Depuis un programme

La clé se met dans l'en-tête, jamais dans l'adresse :

```
curl -H "Authorization: Bearer VOTRE_CLÉ" "https://app.kiwibi.com/api/data/v1/measures?days=7"
```

30 lectures par minute au plus, et un million de lignes par lecture.

### Ce qui n'est jamais donné

- Ce qui est marqué **confidentiel**, les photos, les positions et les noms des personnes.
- Les lieux que la personne qui a créé l'accès ne voit plus. Si elle ne gère plus le compte, l'accès s'arrête.

La liste montre qui a créé chaque accès et quand il a servi pour la dernière fois. **Retirer** (bouton **⋮**) le coupe tout de suite.

## Les webhooks

Un webhook est une adresse que donne votre outil. Quand quelque chose arrive, Kiwibi l'appelle avec un message JSON **signé**.

> Les webhooks se règlent dans **Intégrations** (menu, sous **Gérer**), par le **super administrateur** et les **administrateurs** (pour leurs lieux). 10 webhooks au plus par compte.

### Ajouter un webhook

1. Dans **Intégrations**, choisissez **Ajouter un webhook**.
2. Donnez-lui un **nom** (« Mon n8n », « Home Assistant »…).
3. Collez l'**adresse à appeler**, donnée par votre outil. Elle doit commencer par `https://` et être joignable depuis Internet : Kiwibi refuse les adresses d'un réseau local.
4. Cochez **Envoyer quand** :
   - **Une alerte s'ouvre** / **Une alerte se ferme** ;
   - **Un appareil annonce un événement** (vous pouvez choisir lesquels) ;
   - **Un appareil passe en ligne** / **Un appareil passe hors ligne** ;
   - **Une commande se termine** ;
   - **Une mesure arrive** (vous pouvez choisir lesquelles, et **au plus une fois toutes les** N minutes par appareil et par mesure : la dernière valeur part, les autres attendent).
5. **Lieux suivis** : aucun coché = tout le compte, lieux à venir compris (super administrateur seulement). Vous pouvez aussi limiter à certains appareils.
6. **Jeton (facultatif)** : envoyé dans l'en-tête `Authorization: Bearer`, pour les outils qui le vérifient (n8n : « Header Auth »).
7. Choisissez **Ajouter**.

Kiwibi affiche alors le **secret** du webhook, qui sert à signer chaque envoi. Gardez-le dans votre outil : **il ne sera plus montré**. **Nouveau secret** (la clé) en crée un autre ; l'ancien ne signe plus rien.

### Ce que reçoit votre outil

Un `POST` en JSON, par exemple :

```json
{
  "version": 1,
  "id": "01a2a8c4-…",
  "type": "device.event",
  "at": "2026-12-24T09:12:03Z",
  "account": { "id": "…", "name": "Famille Martin" },
  "place": { "id": "…", "name": "Garage" },
  "device": { "id": "porte-garage", "name": "Porte", "category": "camera" },
  "data": { "code": "motion", "name": "Mouvement", "happenedAt": "2026-12-24T09:12:02Z" },
  "url": "https://app.kiwibi.com/devices/porte-garage"
}
```

- `type` dit ce qui est arrivé : `alert.opened`, `alert.closed`, `device.event`, `device.online`, `device.offline`, `command.done`, `measure.updated`, ou `test` pour un essai.
- `id` reste le même à chaque nouvel essai du même envoi : de quoi écarter un doublon.
- Les codes sont en anglais, les noms dans la langue du compte.
- Ce qu'une carte marque **confidentiel** n'est jamais envoyé.

La page **Intégrations** explique, sous **Brancher un outil**, comment le recevoir dans n8n, Make, Zapier et Home Assistant.

### Vérifier la signature

Chaque envoi porte les en-têtes `webhook-id`, `webhook-timestamp` et `webhook-signature`, au format **Standard Webhooks** : des bibliothèques existent pour la plupart des langages. À la main : HMAC-SHA256 de `id.timestamp.corps` avec le secret (sans `whsec_`, décodé du base64), en base64, précédé de `v1,`. Un exemple en JavaScript est dans la page.

Votre outil ne sait pas vérifier une signature ? Ce n'est pas obligatoire : l'adresse elle-même reste secrète.

### Essais, échecs et pause

Ces gestes sont dans le bouton **⋮** du webhook.

- **Envoyer un essai** envoie un message `test`.
- Sans réponse `2xx` en 15 secondes, Kiwibi réessaie après 5 s, 5 min, 30 min, 2 h, 5 h et 10 h.
- Sans aucun succès pendant **24 heures**, ou si l'outil répond `410`, le webhook **se met en pause** (état « En échec ») et vous êtes prévenu par e-mail (catégorie **Intégrations**). **Reprendre** le relance.
- Vous pouvez aussi le **mettre en pause** vous-même.
- **Journal** montre les envois des **30 derniers jours** : réponse de l'outil, durée, numéro d'essai, et le contenu envoyé.

## Relier Kiwibi à une application d'IA

Les **applications reliées** permettent d'interroger vos appareils depuis Claude, sans confier de clé d'IA à Kiwibi. Kiwibi y joue le rôle de serveur **MCP** (le protocole par lequel ces applications appellent des outils extérieurs).

- L'application **lit** ce que vous voyez, avec vos droits ; elle ne peut **rien modifier ni commander**. Les appareils fermés à l'assistant restent fermés.
- C'est **fermé par défaut**. Le super administrateur choisit **Ouvrir aux utilisateurs du compte** dans **Mon compte**, rubrique **Applications et IA**, carte **Applications reliées**. Chaque utilisateur relie ensuite la sienne. **Fermer pour tout le compte** coupe tout de suite toutes les applications reliées.

### Relier Claude

1. Dans **Mon compte**, rubrique **Applications et IA**, copiez l'**adresse à donner à Claude**.
2. Dans Claude, sur le web : **Connecteurs**, puis **Ajouter un connecteur personnalisé**, et collez l'adresse.
3. Kiwibi vous demande de vous connecter et de donner votre accord.

La carte liste ensuite vos applications reliées, avec la date de liaison et du dernier usage ; **Retirer** coupe l'une d'elles. Un e-mail vous prévient de chaque nouvelle liaison. Changer de mot de passe déconnecte aussi les applications reliées.

> Kiwibi accepte les applications connues de son installation : Claude et Claude Code sont prévus d'office. Une autre application MCP doit être ajoutée par celui qui installe Kiwibi (voir la partie Installation).

## Ensuite

- Les écrans muraux
- Kiwa, l'assistant intégré à Kiwibi
- E-mails et notifications
