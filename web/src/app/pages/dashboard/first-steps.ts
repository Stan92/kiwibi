import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, input, output } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { Device } from '../../core/models';
import { Park } from '../../core/park';
import { Session } from '../../core/session';
import { mark } from '../../core/translation';
import { Dialogs } from '../../shared/dialogs';
import { DeviceActions } from '../devices/device-actions';
import { PlaceDialog } from '../places/places';

/** Où en est le premier branchement, d'après le serveur. */
export interface FirstSteps {
  place: boolean;
  /** L'appareil le plus récent, qui attend sa carte. */
  waiting: { id: string; name: string } | null;
}

type StepState = 'done' | 'current' | 'later';

/**
 * Les trois étapes du premier branchement, en haut du tableau de bord, tant qu'aucune carte du compte n'a été vue.
 * Chaque étape a son bouton, qui ouvre la fenêtre voulue sans changer de page.
 */
@Component({
  selector: 'kiwibi-first-steps',
  imports: [TranslatePipe],
  template: `
    <section class="card kb-first-steps mb-4" aria-labelledby="first-steps-title">
      <div class="card-header kb-head"><h2 class="h3 mb-0" id="first-steps-title">{{ 'Premiers pas' | translate }}</h2></div>
      <div class="card-body pt-0">
        <p>{{ 'Trois étapes pour voir les mesures de votre première carte ici.' | translate }}</p>
        <ol class="kb-first-steps-list">
          @for (step of view(); track step.name; let i = $index) {
            <li [class]="step.state">
              <span class="kb-first-steps-mark" aria-hidden="true">
                @if (step.state === 'done') { <i class="bi bi-check-lg"></i> } @else { {{ i + 1 }} }
              </span>
              <div class="flex-grow-1">
                <strong>{{ step.name | translate }}</strong>
                <span class="visually-hidden"> {{ states[step.state] | translate }}</span>
                @if (step.state === 'current') {
                  <p class="small text-secondary mb-2">{{ step.text | translate: step.params }}</p>
                  @if (step.action) {
                    <button type="button" class="btn btn-primary btn-sm" (click)="step.action()">{{ step.button | translate }}</button>
                  }
                }
              </div>
            </li>
          }
        </ol>
      </div>
    </section>
  `,
})
export class FirstStepsCard {
  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);
  private readonly actions = inject(DeviceActions);
  private readonly park = inject(Park);
  private readonly session = inject(Session);

  readonly steps = input.required<FirstSteps>();
  /** Une étape vient d'être faite : le tableau de bord se relit. */
  readonly changed = output();

  protected readonly states: Record<StepState, string> = {
    done: mark('(fait)'),
    current: mark('(à faire maintenant)'),
    later: mark('(ensuite)'),
  };

  protected readonly view = computed(() => {
    const { place, waiting } = this.steps();
    const state = (done: boolean, ready: boolean): StepState => (done ? 'done' : ready ? 'current' : 'later');
    return [
      {
        name: mark('Créer un lieu'),
        state: state(place, true),
        // Seul le super administrateur crée les lieux : un administrateur attend qu'on lui en confie un.
        text: this.session.isSuper()
          ? mark('Votre maison, votre bureau… Les appareils y seront rangés.')
          : mark('Demandez au super administrateur du compte de vous confier un lieu.'),
        params: {},
        button: mark('Créer un lieu'),
        action: this.session.isSuper() ? () => this.createPlace() : null,
      },
      {
        name: mark('Ajouter un appareil'),
        state: state(waiting !== null, place),
        text: mark("Donnez-lui un nom et un lieu : Kiwibi crée sa clé et son code de connexion."),
        params: {},
        button: mark('Ajouter un appareil'),
        action: () => this.addDevice(),
      },
      {
        name: mark('Relier la carte'),
        state: state(false, waiting !== null),
        text: mark("« {{name}} » attend sa carte : donnez-lui le code de connexion (QR code). Elle apparaîtra en ligne dès sa première connexion."),
        params: { name: waiting?.name },
        button: mark('Afficher le code'),
        action: waiting ? () => this.link(waiting.id) : null,
      },
    ];
  });

  private async createPlace(): Promise<void> {
    if ((await this.dialogs.open(PlaceDialog, { place: null })).done) this.done();
  }

  private async addDevice(): Promise<void> {
    if (await this.actions.edit(null)) this.done();
  }

  /** Le code se recrée : celui de la création n'est gardé nulle part en clair. */
  private async link(id: string): Promise<void> {
    const device = await firstValueFrom(this.http.get<Device>(`/api/devices/${id}`));
    if (await this.actions.renewKey(device, true)) this.done();
  }

  private done(): void {
    this.park.reload();
    this.changed.emit();
  }
}
