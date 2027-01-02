import { Component, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { Compatible, Spoken } from '../../core/compatible';
import { MachineBoxes } from '../../core/machines';
import { Sensors } from '../../core/sensors';
import { mark } from '../../core/translation';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';
import { SearchBox } from '../../shared/search-box';
import { CompatibleList } from '../compatible/compatible-list';

export type Addition = 'card' | 'sensor' | 'zigbee' | 'relay' | 'machine';

/** Ce que l'on ajoute. Ne s'ouvre que s'il y a autre chose à proposer qu'une carte. */
@Component({
  imports: [CompatibleList, DialogFrame, RouterLink, SearchBox, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="'Que voulez-vous ajouter ?' | translate" [bare]="true" (cancel)="close()">
      <div class="d-grid gap-3 mb-4">
        <kiwibi-search fieldId="add-search" [hint]="'Aqara, Shelly, E2206, ampoule…' | translate" (search)="text.set($event)" />
        @if (text().length > 1) {
          <kiwibi-compatible-list [text]="text()" (picked)="found = $event; close()" (heard)="heard = $event; close()" />
        } @else {
          <p class="small text-secondary mb-0">{{ 'Tapez sa marque, ou la référence écrite sur sa boîte : Kiwibi dit si ça marche, et ouvre le bon endroit.' | translate }}</p>
        }
      </div>
      <h3 class="h5">{{ 'Ou choisissez vous-même' | translate }}</h3>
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
  /** L'appareil trouvé dans le catalogue. */
  found: Compatible | null = null;
  /** Inconnu du catalogue : ce que la personne lit sur sa boîte. */
  heard: Spoken | null = null;

  protected readonly text = signal('');

  private readonly sensors = inject(Sensors);
  private readonly boxes = inject(MachineBoxes);
  protected readonly choices: { code: Addition; icon: string; color: string; name: string; detail: string }[] = [
    { code: 'card', icon: 'bi-cpu', color: 'other', name: mark('Une carte Kiwibi'), detail: mark('Un appareil qui utilise notre programme') },
    ...(!this.sensors.open() ? [] : [
      { code: 'sensor' as const, icon: 'bi-broadcast', color: 'temperature', name: mark('Un capteur du commerce'), detail: this.sensors.web() ? mark('Il envoie ses mesures en MQTT ou par HTTPS') : mark('Il envoie ses mesures en MQTT') },
      { code: 'zigbee' as const, icon: 'bi-diagram-3', color: 'gateway', name: mark('Zigbee2MQTT'), detail: mark("Tous ses appareils Zigbee d'un coup") },
    ]),
    ...(this.sensors.web() ? [{ code: 'relay' as const, icon: 'bi-broadcast-pin', color: 'gateway', name: mark('Un serveur LoRaWAN'), detail: mark('ChirpStack, Actility, The Things Stack') }] : []),
    ...(this.boxes.allowed() ? [{ code: 'machine' as const, icon: 'bi-gear-wide-connected', color: 'heat', name: mark('Une machine Modbus'), detail: mark('Chambre froide, pompe, compteur : lue par un boîtier') }] : []),
  ];
}
