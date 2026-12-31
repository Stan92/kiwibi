import { Component, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';

/** Ce qu'il faut savoir pour brancher un outil : le format, la signature, et un mot par outil connu. */
@Component({
  selector: 'kiwibi-integration-help',
  imports: [TranslatePipe],
  template: `
    <section class="card" [attr.aria-label]="'Brancher un outil' | translate">
      <div class="card-header"><h2 class="h3 mb-0">{{ 'Brancher un outil' | translate }}</h2></div>
      <div class="card-body">
        <h3 class="h5">n8n</h3>
        <p>{{ "Ajoutez un nœud « Webhook », méthode POST, et collez son adresse de production (/webhook/…). Pour plus de sûreté, choisissez « Header Auth » et donnez le même jeton ici." | translate }}</p>
        <h3 class="h5">Make</h3>
        <p>{{ "Ajoutez le module « Webhooks › Custom webhook » et collez son adresse. Cliquez ensuite sur « Envoyer un essai » : Make apprend la forme des messages avec le premier reçu." | translate }}</p>
        <h3 class="h5">Zapier</h3>
        <p>{{ "Choisissez le déclencheur « Webhooks by Zapier › Catch Hook » (offres payantes de Zapier) et collez son adresse." | translate }}</p>
        <h3 class="h5">Home Assistant</h3>
        <p>{{ "Créez une automatisation avec le déclencheur « Webhook » et désactivez l'option qui le limite au réseau local (local_only). L'adresse est https://votre-adresse/api/webhook/identifiant : votre Home Assistant doit être joignable depuis Internet. Le message se lit dans trigger.json." | translate }}</p>

        <h3 class="h5 mt-4">{{ 'Ce que reçoit votre outil' | translate }}</h3>
        <p>{{ "Un POST en JSON. « type » dit ce qui est arrivé ; « id » est le même à chaque nouvel essai, de quoi écarter un doublon. Les codes sont en anglais, les noms dans la langue du compte. Ce qu'une carte marque confidentiel n'est pas envoyé." | translate }}</p>
        <pre class="kb-code small bg-body-tertiary p-2 overflow-auto">{{ example }}</pre>
        <p>{{ "Sans réponse 2xx en 15 secondes, Kiwibi réessaie après 5 s, 5 min, 30 min, 2 h, 5 h et 10 h. Sans aucun succès pendant 24 heures, ou si l'outil répond 410, le webhook se met en pause et vous êtes prévenu par e-mail." | translate }}</p>

        <h3 class="h5 mt-4">{{ 'Vérifier la signature' | translate }}</h3>
        <p>
          {{ "Chaque envoi porte les en-têtes webhook-id, webhook-timestamp et webhook-signature, au format « Standard Webhooks » : des bibliothèques existent pour la plupart des langages. À la main : HMAC-SHA256 de « id.timestamp.corps » avec le secret (sans « whsec_ », décodé du base64), en base64, précédé de « v1, »." | translate }}
        </p>
        <button type="button" class="btn btn-link p-0" [attr.aria-expanded]="code()" (click)="code.set(!code())">
          {{ code() ? ("Cacher l'exemple" | translate) : ('Voir un exemple en JavaScript' | translate) }}
        </button>
        @if (code()) {
          <pre class="kb-code small bg-body-tertiary p-2 mt-2 mb-0">{{ verify }}</pre>
        }
      </div>
    </section>
  `,
})
export class IntegrationHelp {
  protected readonly code = signal(false);

  protected readonly example = JSON.stringify({
    version: 1,
    id: '01a2a8c4-…',
    type: 'device.event',
    at: '2026-12-24T09:12:03Z',
    account: { id: '…', name: 'Famille Martin' },
    place: { id: '…', name: 'Garage' },
    device: { id: 'porte-garage', name: 'Porte', category: 'camera' },
    data: { code: 'motion', name: 'Mouvement', happenedAt: '2026-12-24T09:12:02Z' },
    url: 'https://app.kiwibi.com/devices/porte-garage',
  }, null, 2);

  protected readonly verify = `import { createHmac, timingSafeEqual } from 'node:crypto';

function fromKiwibi(headers, body, secret) {
  const id = headers['webhook-id'], at = headers['webhook-timestamp'];
  if (Math.abs(Date.now() / 1000 - Number(at)) > 300) return false;   // plus de 5 minutes : rejoué
  const key = Buffer.from(secret.replace(/^whsec_/, ''), 'base64');
  const expected = 'v1,' + createHmac('sha256', key).update(\`\${id}.\${at}.\${body}\`).digest('base64');
  return headers['webhook-signature'].split(' ').some((s) =>
    s.length === expected.length && timingSafeEqual(Buffer.from(s), Buffer.from(expected)));
}`;
}
