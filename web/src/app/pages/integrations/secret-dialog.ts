import { Component } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { CopyField } from '../../shared/copy-field';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';

/** Le secret d'un webhook, montré une seule fois. */
@Component({
  imports: [DialogFrame, CopyField, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="'Secret du webhook' | translate" [label]="'Terminé' | translate" [closeOnly]="true" (save)="close()" (cancel)="close()">
      <p>{{ "Kiwibi signe chaque envoi avec ce secret, au format « Standard Webhooks ». Gardez-le dans votre outil : il ne sera plus montré." | translate }}</p>
      <kiwibi-copy fieldId="hook-secret" [label]="'Secret' | translate" [value]="secret" />
      <p class="small text-secondary mt-3 mb-0">
        {{ "Pas besoin de vérifier la signature si votre outil ne le sait pas : l'adresse elle-même reste secrète." | translate }}
      </p>
    </kiwibi-dialog>
  `,
})
export class SecretDialog extends DialogBase {
  secret = '';
}
