import { Component, computed, inject, input, model, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { Catalog, Values, groupOrders } from '../../core/catalog';
import { elementKey, everyElement } from '../../core/elements';
import { RoomLight, RoomTarget, Rooms } from '../../core/rooms';
import { ScenarioDevice, ScenarioStep, emptyStep, lightsOrder, sceneOrder } from '../../core/scenarios';
import { Scenes } from '../../core/scenes';
import { Target, orderOf, targetFor, targetsOf, valuesFor } from '../../core/targets';
import { Aim, RoomFields, firstAim } from '../../shared/room-fields';
import { OrderFields } from '../devices/order-fields';

/** Une commande d'un scénario : à quel appareil, laquelle, et avec quelles valeurs ; ou une pièce, ou une ambiance. */
@Component({
  selector: 'kiwibi-step-fields',
  imports: [OrderFields, RoomFields, TranslatePipe],
  template: `
    @if (lights().length || step().room || scenes.all()?.length || aim() === 'scene') {
      <kiwibi-room-fields [lights]="lights()" [aim]="aim()" (aimChange)="turnTo($event)" [room]="step().room ?? null" (roomChange)="pickRoom($event)" [data]="step().data" (dataChange)="fill($event)" [scene]="step().scene ?? null" (sceneChange)="pickScene($event)" />
    }
    @if (aim() === 'device') {
    <div>
      <label class="form-label" for="step-device">{{ 'Appareil' | translate }}</label>
      <select #place id="step-device" class="form-select" (change)="chooseTarget(place.value)">
        <option value="" [selected]="!step().deviceId">{{ 'Choisir…' | translate }}</option>
        @for (one of choices(); track one.device.id) {
          @let name = one.device.name + ' (' + rooms.where(one.device) + ')';
          @if (one.targets[0].element) {
            <!-- Une passerelle : ses ampoules, puis elle-même si elle a ses propres commandes. -->
            <optgroup [label]="name">
              @for (target of one.targets; track target.element + '/' + target.kind) {
                <option [value]="keyOf(one.device.id, target)" [selected]="chosen(one.device.id, target)">{{ target.element ? target.name : name }}</option>
              }
            </optgroup>
          } @else {
            <option [value]="one.device.id" [selected]="one.device.id === step().deviceId">{{ name }}</option>
          }
        }
      </select>
    </div>
    @if (target()) {
      <div>
        <label class="form-label" for="step-order">{{ 'Commande' | translate }}</label>
        <select #list id="step-order" class="form-select" (change)="chooseOrder(list.value)">
          <option value="" [selected]="!order()">{{ 'Choisir…' | translate }}</option>
          @for (group of groups(); track group.name) {
            <optgroup [label]="group.name">
              @for (one of group.orders; track one.code) {
                <option [value]="one.code" [selected]="one.code === step().type">{{ one.name }}</option>
              }
            </optgroup>
          }
        </select>
      </div>
    }
    @if (order(); as chosen) {
      <kiwibi-order-fields prefix="step" [order]="chosen" [values]="step().data" (valuesChange)="fill($event)" />
    }
    }
  `,
  host: { class: 'kb-fields' },
})
export class StepFields {
  readonly step = model.required<ScenarioStep>();
  readonly devices = input.required<ScenarioDevice[]>();

  /** Les lumières d'aujourd'hui. Vide : seulement des appareils à choisir. */
  readonly lights = input<RoomLight[]>([]);

  private readonly catalog = inject(Catalog);
  protected readonly rooms = inject(Rooms);
  protected readonly scenes = inject(Scenes);

  /** Seulement ceux qui ont une commande à recevoir, eux-mêmes ou par leurs éléments. */
  protected readonly choices = computed(() => this.devices()
    .map((device) => ({ device, targets: targetsOf(device, this.catalog.of(device.id)) })).filter((one) => one.targets.length));
  private readonly found = computed(() => this.choices().find((one) => one.device.id === this.step().deviceId));
  /** « Toutes les ampoules » et « tous les volets » ont la même marque : la sorte choisie les distingue avant qu'une commande le soit. */
  private readonly kind = signal('');
  protected readonly target = computed(() => targetFor(this.found()?.targets ?? [], this.step().type || `${this.kind()}.`, this.step().data));
  protected readonly groups = computed(() => groupOrders(this.target()?.orders ?? []));
  protected readonly order = computed(() => orderOf(this.target(), this.step().type, this.found()?.device.state ?? {}));

  /** Ce que l'étape dit déjà ; vide, ce qui vient d'être touché, ou ce qui est le plus probable. */
  private readonly asked = signal<Aim | null>(null);
  protected readonly aim = computed<Aim>(() => (this.step().type === sceneOrder ? 'scene' : this.step().room ? 'room' : this.step().deviceId ? 'device' : this.asked() ?? firstAim(this.lights())));

  protected turnTo(aim: Aim): void {
    if (aim === this.aim()) return;
    this.asked.set(aim);
    this.step.set(aim === 'scene' ? { ...emptyStep(), type: sceneOrder } : emptyStep());
  }

  protected pickScene(scene: string | null): void {
    this.step.set({ ...emptyStep(), type: sceneOrder, scene });
  }

  protected pickRoom(room: RoomTarget | null): void {
    this.step.update(({ data }) => ({ ...emptyStep(), type: lightsOrder, data, room }));
  }

  protected keyOf(device: string, target: Target): string {
    return !target.element ? device : `${device}/${target.element}` + (target.element === everyElement ? `/${target.kind}` : '');
  }

  protected chosen(device: string, target: Target): boolean {
    return device === this.step().deviceId && target === this.target();
  }

  protected chooseTarget(key: string): void {
    const [deviceId, element, kind = ''] = key.split('/');
    this.kind.set(kind);
    this.step.set({ deviceId, type: '', data: element ? { [elementKey]: element } : {} });
    const [only, ...others] = this.target()?.orders ?? [];
    if (only && !others.length) this.chooseOrder(only.code);
  }

  protected chooseOrder(type: string): void {
    const [target, order] = [this.target()!, orderOf(this.target(), type, this.found()!.device.state)];
    const kept: Values = target.element ? { [elementKey]: target.element } : {};
    this.step.update((step) => ({ ...step, type, data: order ? valuesFor(target, order, this.found()!.device) : kept }));
  }

  protected fill(data: Values): void {
    // « Éteindre » peut se toucher avant la pièce.
    this.step.update((step) => ({ ...step, data, type: this.aim() === 'room' ? lightsOrder : step.type }));
  }
}
