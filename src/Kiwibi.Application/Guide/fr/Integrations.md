# Intégrations

Kiwibi peut prévenir vos autres outils (n8n, Make, Zapier, Home Assistant, votre propre programme…) par des **webhooks**, et répondre aux questions d'une application d'IA comme Claude par **MCP**.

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
