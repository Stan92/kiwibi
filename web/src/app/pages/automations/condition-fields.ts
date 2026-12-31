import { httpResource } from '@angular/common/http';
import { Component, computed, inject, input, model } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { Catalog, DeviceReports } from '../../core/catalog';
import { Clock } from '../../core/clock';
import { label, split } from '../../core/elements';
import { latest } from '../../core/latest';
import { Device } from '../../core/models';
import { Rooms } from '../../core/rooms';
import { refreshOnChange, reloader } from '../../core/refresh';
import { ScenarioCondition, ScenarioDevice } from '../../core/scenarios';
import { t } from '../../core/translation';

/** Au-delà, une mesure ne dit plus rien du moment : la même durée que sur le serveur. */
const fresh = 3_600_000;

/** Ce qui peut se vérifier sur un appareil : une de ses mesures, ou l'état d'une chose précise qu'il porte. */
interface Check {
  key: string;
  name: string;
  set: Pick<ScenarioCondition, 'kind' | 'signal' | 'element'>;
}

const keyOf = ({ kind, signal, element }: Check['set']): string => `${kind} ${signal} ${element ?? ''}`;

/** « Seulement si… un appareil » : lequel, quoi, et la valeur du moment, pour choisir sans deviner. */
@Component({
  selector: 'kiwibi-condition-fields',
  host: { class: 'kb-fields' },
  imports: [TranslatePipe],
  template: `
    <div>
      <label class="form-label" for="if-device">{{ 'Quel appareil ?' | translate }}</label>
      <select #which id="if-device" class="form-select" (change)="chooseDevice(which.value)">
        <option value="" [selected]="!condition().deviceId">{{ 'Choisir…' | translate }}</option>
        @for (one of choices(); track one.id) {
          <option [value]="one.id" [selected]="one.id === condition().deviceId">{{ one.name }} ({{ rooms.where(one) }})</option>
        }
      </select>
      @if (!choices().length) {
        <p class="form-text mb-0">{{ "Aucun de vos appareils n'a de mesure ni d'état à vérifier." | translate }}</p>
      }
    </div>
    @if (condition().deviceId) {
      <div>
        <label class="form-label" for="if-what">{{ 'Que vérifier ?' | translate }}</label>
        <select #what id="if-what" class="form-select" (change)="chooseCheck(what.value)">
          @for (one of checks(); track one.key) {
            <option [value]="one.key" [selected]="one.key === chosen()">{{ one.name }}</option>
          }
        </select>
      </div>
      @if (condition().kind === 'state') {
        <div>
          <div class="form-label" id="if-value">{{ 'Il faut que ce soit' | translate }}</div>
          <div class="kb-segments" role="group" aria-labelledby="if-value">
            @for (one of values(); track one.code) {
              <button type="button" class="btn btn-plain" [class.active]="one.code === condition().state" [attr.aria-pressed]="one.code === condition().state" (click)="patch({ state: one.code })">{{ one.name }}</button>
            }
          </div>
        </div>
      } @else {
        <div>
          <div class="form-label" id="if-side">{{ 'Il faut que ce soit' | translate }}</div>
          <div class="kb-segments" role="group" aria-labelledby="if-side">
            <button type="button" class="btn btn-plain" [class.active]="condition().comparison !== 'below'" [attr.aria-pressed]="condition().comparison !== 'below'" (click)="patch({ comparison: 'above' })">{{ 'au-dessus de' | translate }}</button>
            <button type="button" class="btn btn-plain" [class.active]="condition().comparison === 'below'" [attr.aria-pressed]="condition().comparison === 'below'" (click)="patch({ comparison: 'below' })">{{ 'au-dessous de' | translate }}</button>
          </div>
        </div>
        <div>
          <label class="form-label" for="if-limit">{{ 'Valeur' | translate }}{{ unit() ? ' (' + unit() + ')' : '' }}</label>
          <input #limit id="if-limit" type="number" step="any" class="form-control" [value]="condition().threshold ?? ''" (input)="setLimit(limit.value)" />
        </div>
      }
      @if (now(); as text) {
        <p class="kb-hint mb-0" role="status"><i class="bi bi-info-circle" aria-hidden="true"></i><span>{{ text }}</span></p>
      }
    }
    <p class="form-text m-0">{{ "Vérifié au moment de partir. Si Kiwibi ne le sait pas (appareil hors ligne), rien ne part." | translate }}</p>
  `,
})
export class ConditionFields {
  readonly condition = model.required<ScenarioCondition>();
  readonly devices = input.required<ScenarioDevice[]>();
  readonly reports = input.required<DeviceReports | null>();

  private readonly catalog = inject(Catalog);
  private readonly clock = inject(Clock);
  protected readonly rooms = inject(Rooms);

  protected readonly choices = computed(() => this.devices().filter((d) => this.checksOf(d).length || d.id === this.condition().deviceId));
  private readonly device = computed(() => this.devices().find((d) => d.id === this.condition().deviceId));
  private readonly words = computed(() => this.catalog.of(this.condition().deviceId));
  protected readonly chosen = computed(() => keyOf(this.condition()));
  /** Ce qui est déjà choisi reste, même si l'appareil ne l'envoie plus. */
  protected readonly checks = computed(() => {
    const [found, { kind, signal, element }] = [this.device() ? this.checksOf(this.device()!) : [], this.condition()];
    if (!signal || found.some((one) => one.key === this.chosen())) return found;
    return [...found, { key: this.chosen(), name: kind === 'measure' ? this.words().name(signal) : t('Un élément qui n’est plus là'), set: { kind, signal, element } }];
  });
  protected readonly values = computed(() => this.words().lasting().find((s) => s.code === this.condition().signal)?.values ?? []);
  protected readonly unit = computed(() => this.words().signal(this.condition().signal ?? '')?.unit ?? null);

  // La fiche de l'appareil : ses dernières mesures et l'état de ce qu'il porte.
  private readonly resource = httpResource<Device>(() => (this.condition().deviceId ? `/api/devices/${encodeURIComponent(this.condition().deviceId)}` : undefined));
  private readonly live = latest(this.resource, () => this.condition().deviceId);
  protected readonly now = computed(() => {
    const [live, { kind, signal, element }] = [this.live(), this.condition()];
    if (!live || !signal) return null;
    const unknown = t('En ce moment, Kiwibi ne le sait pas.');
    if (!live.online) return unknown;
    if (kind === 'measure') {
      const last = live.latest.find((l) => l.metric.split('.', 1)[0] === signal && this.clock.now() - Date.parse(l.at) < fresh);
      return last ? t('En ce moment : {{value}}.', { value: this.words().measure({ metric: signal, value: last.value }) }) : unknown;
    }
    const value = live.elements.find((e) => e.id === element)?.state?.[split(signal)?.code ?? ''];
    const name = this.values().find((v) => v.code === value)?.name;
    return name ? t('En ce moment : {{value}}.', { value: name }) : unknown;
  });

  constructor() {
    refreshOnChange(reloader(this.resource), 1000);
  }

  private checksOf(device: ScenarioDevice): Check[] {
    const words = this.catalog.of(device.id);
    const measures = this.catalog.reported(this.reports(), 'measure', device.id).map(({ code, name }) => ({ name, set: { kind: 'measure' as const, signal: code, element: null } }));
    const states = device.elements.flatMap((element) => {
      const lasting = words.lasting().filter((s) => split(s.code)?.kind === element.kind);
      const name = label(element, words.kind(element.kind)?.name ?? '');
      return lasting.map((s) => ({
        // « Fenêtre du salon » suffit s'il n'a qu'un état.
        name: lasting.length > 1 ? t('{{element}}, {{state}}', { element: name, state: s.name }) : name,
        set: { kind: 'state' as const, signal: s.code, element: element.id },
      }));
    });
    return [...states, ...measures].map((one) => ({ ...one, key: keyOf(one.set) }));
  }

  protected patch(changes: Partial<ScenarioCondition>): void {
    this.condition.update((one) => ({ ...one, ...changes }));
  }

  protected chooseDevice(deviceId: string): void {
    const device = this.devices().find((d) => d.id === deviceId);
    const first = device && this.checksOf(device)[0];
    this.condition.set({ deviceId, kind: 'measure', signal: null, element: null, comparison: null, threshold: null, state: null });
    if (first) this.choose(first);
  }

  protected chooseCheck(key: string): void {
    const found = this.checks().find((one) => one.key === key);
    if (found) this.choose(found);
  }

  private choose({ set }: Check): void {
    const state = set.kind === 'state' ? this.words().lasting().find((s) => s.code === set.signal)?.values[0]?.code ?? null : null;
    this.patch({ ...set, state, comparison: set.kind === 'measure' ? 'above' : null, threshold: null });
  }

  protected setLimit(text: string): void {
    this.patch({ threshold: text.trim() === '' || !Number.isFinite(+text) ? null : +text });
  }
}
