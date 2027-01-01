import { Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { MachineBoxes } from '../../core/machines';
import { Sensors } from '../../core/sensors';
import { mark } from '../../core/translation';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';

export type Addition = 'card' | 'sensor' | 'zigbee' | 'machine';

/** Ce que l'on ajoute. Ne s'ouvre que s'il y a autre chose à proposer qu'une carte. */
@Component({
  imports: [DialogFrame, RouterLink, TranslatePipe],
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
      <p class="mt-3 mb-0"><a routerLink="/help" (click)="close()"><i class="bi bi-question-circle me-1" aria-hidden="true"></i>{{ "Comment installer mon matériel ?" | translate }}</a></p>
    </kiwibi-dialog>
  `,
})
export class AddChoice extends DialogBase {
  /** Null : fermée sans choisir. */
  choice: Addition | null = null;

  private readonly open = inject(Sensors).open;
  private readonly boxes = inject(MachineBoxes);
  protected readonly choices: { code: Addition; icon: string; color: string; name: string; detail: string }[] = [
    { code: 'card', icon: 'bi-cpu', color: 'other', name: mark('Une carte Kiwibi'), detail: mark('Un appareil qui utilise notre programme') },
    ...(!this.open() ? [] : [
      { code: 'sensor' as const, icon: 'bi-broadcast', color: 'temperature', name: mark('Un capteur du commerce'), detail: mark('Il envoie ses mesures en MQTT') },
      { code: 'zigbee' as const, icon: 'bi-diagram-3', color: 'gateway', name: mark('Zigbee2MQTT'), detail: mark("Tous ses appareils Zigbee d'un coup") },
    ]),
    ...(this.boxes.allowed() ? [{ code: 'machine' as const, icon: 'bi-gear-wide-connected', color: 'heat', name: mark('Une machine Modbus'), detail: mark('Chambre froide, pompe, compteur : lue par un boîtier') }] : []),
  ];
}
