import { Component } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { mark } from '../../core/translation';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';

export type Addition = 'card' | 'sensor' | 'zigbee';

/** Ce que l'on ajoute. Ne s'ouvre que si cette installation reçoit aussi les capteurs du commerce. */
@Component({
  imports: [DialogFrame, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="'Que voulez-vous ajouter ?' | translate" [bare]="true" (cancel)="close()">
      <div class="kb-choices">
        @for (one of choices; track one.code) {
          <button type="button" (click)="choice = one.code; close()">
            <span class="kb-kind" [class]="one.color"><i class="bi" [class]="one.icon" aria-hidden="true"></i></span>
            <span><strong>{{ one.name | translate }}</strong><span class="detail">{{ one.detail | translate }}</span></span>
          </button>
        }
      </div>
    </kiwibi-dialog>
  `,
})
export class AddChoice extends DialogBase {
  /** Null : fermée sans choisir. */
  choice: Addition | null = null;

  protected readonly choices: { code: Addition; icon: string; color: string; name: string; detail: string }[] = [
    { code: 'card', icon: 'bi-cpu', color: 'other', name: mark('Une carte Kiwibi'), detail: mark('Un appareil qui utilise notre programme') },
    { code: 'sensor', icon: 'bi-broadcast', color: 'temperature', name: mark('Un capteur du commerce'), detail: mark('Il envoie ses mesures en MQTT') },
    { code: 'zigbee', icon: 'bi-diagram-3', color: 'gateway', name: mark('Zigbee2MQTT'), detail: mark("Tous ses appareils Zigbee d'un coup") },
  ];
}
