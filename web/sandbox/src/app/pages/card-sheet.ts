import { Component, computed, inject, input, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { Clock } from '@kiwibi/core/clock';
import { isOn, lightCodes, lightOf } from '@kiwibi/core/elements';
import { errorMessage } from '@kiwibi/core/errors';
import { ago } from '@kiwibi/core/format';
import { locale } from '@kiwibi/core/locale';
import { mark, t } from '@kiwibi/core/translation';
import { CardState, CardView, LampView, MeasureView, Space, Touch } from '../core/space';

/** Le symbole de chaque profil de carte virtuelle. */
const icons: Record<string, string> = {
  compagnon: 'bi-display', ronde: 'bi-smartwatch', camera: 'bi-camera-video', passerelle: 'bi-lightbulb',
};

const states: Record<CardState, string> = {
  online: mark('En ligne'), connecting: mark('Connexion…'), unplugged: mark('Débranchée'), restarting: mark('Redémarrage…'),
};

/** Les derniers ordres montrés ; la carte en garde un peu plus. */
const shownOrders = 5;

/**
 * La fiche matérielle d'une carte virtuelle : ce que la vraie carte montrerait (réglages reçus, ampoules, ordres), et
 * des commandes « comme si on la touchait » : un événement, une mesure, un débranchement, un redémarrage, un plantage.
 */
@Component({
  selector: 'kiwibi-card-sheet',
  imports: [TranslatePipe],
  template: `
    @let c = card();
    <article class="card kb-sheet" [attr.aria-labelledby]="'sheet-' + c.profile">
      <header class="kb-sheet-head">
        <i class="bi {{ icon() }}" aria-hidden="true"></i>
        <div class="kb-sheet-title">
          <h3 class="h5 mb-0" [id]="'sheet-' + c.profile">{{ c.name }}</h3>
          <span class="small text-secondary">{{ 'Programme {{version}}' | translate: { version: c.version } }}</span>
        </div>
        <span class="kb-state" [class.off]="c.state !== 'online'">{{ stateText() }}</span>
      </header>

      <div class="kb-sheet-body">
        @if (problem(); as message) {
          <p class="text-danger small mb-0" role="alert">{{ message }}</p>
        }

        <section [attr.aria-label]="'Ce que montre la carte' | translate">
          <h4 class="kb-sheet-label">{{ 'Ce que montre la carte' | translate }}</h4>
          @if (c.lamps.length) {
            <ul class="kb-sheet-lamps">
              @for (lamp of c.lamps; track $index) {
                <li>
                  <span class="kb-sheet-lamp" [class.on]="isOn(lamp.state)" [style.background]="glow(lamp)" aria-hidden="true"></span>
                  <span class="kb-sheet-name">{{ lamp.name || ('Ampoule sans nom' | translate) }}</span>
                  <span class="text-secondary">{{ lampText(lamp) }}</span>
                </li>
              }
            </ul>
          }
          @if (c.settings.length) {
            <dl class="kb-sheet-settings">
              @for (setting of c.settings; track setting.code) {
                <div><dt>{{ setting.name }}</dt><dd>{{ setting.value }}</dd></div>
              }
            </dl>
          } @else if (!c.lamps.length) {
            <p class="text-secondary small mb-0">{{ 'Aucun réglage reçu pour l\\'instant. Changez-en un depuis Kiwibi : il s\\'affiche ici.' | translate }}</p>
          }
        </section>

        @if (c.measures.length) {
          <section [attr.aria-label]="'Mesures' | translate">
            <h4 class="kb-sheet-label">{{ 'Mesures' | translate }}</h4>
            @for (m of c.measures; track m.code) {
              <div class="kb-sheet-measure">
                <label class="form-label mb-0" [for]="c.profile + '-' + m.code">{{ m.name }}</label>
                <output [for]="c.profile + '-' + m.code">{{ shown(m) }}</output>
                <input type="range" class="form-range" [id]="c.profile + '-' + m.code" [min]="m.min" [max]="m.max" [step]="step(m)"
                  [value]="valueOf(m)" [disabled]="c.state !== 'online'"
                  (input)="drag(m, $event)" (change)="set(m, $event)" />
              </div>
            }
          </section>
        }

        @if (c.events.length) {
          <section [attr.aria-label]="'Faire arriver' | translate">
            <h4 class="kb-sheet-label">{{ 'Faire arriver' | translate }}</h4>
            <div class="kb-sheet-buttons">
              @for (event of c.events; track event.type) {
                <button type="button" class="btn btn-outline-primary btn-sm" [disabled]="c.state !== 'online' || busy()" (click)="happen(event.type)">
                  {{ event.name }}
                </button>
              }
            </div>
          </section>
        }

        <section [attr.aria-label]="'La carte' | translate">
          <h4 class="kb-sheet-label">{{ 'La carte' | translate }}</h4>
          <div class="kb-sheet-buttons">
            @if (c.state === 'unplugged') {
              <button type="button" class="btn btn-outline-secondary btn-sm" [disabled]="busy()" (click)="touch('plug')">
                <i class="bi bi-plug me-1" aria-hidden="true"></i>{{ 'Rebrancher' | translate }}
              </button>
            } @else {
              <button type="button" class="btn btn-outline-secondary btn-sm" [disabled]="busy() || c.state === 'restarting'" (click)="touch('unplug')">
                <i class="bi bi-plug me-1" aria-hidden="true"></i>{{ 'Débrancher' | translate }}
              </button>
            }
            <button type="button" class="btn btn-outline-secondary btn-sm" [disabled]="busy() || c.state !== 'online'" (click)="touch('restart')">
              <i class="bi bi-arrow-clockwise me-1" aria-hidden="true"></i>{{ 'Redémarrer' | translate }}
            </button>
            <button type="button" class="btn btn-outline-danger btn-sm" [disabled]="busy() || c.state !== 'online'" (click)="touch('crash')">
              <i class="bi bi-lightning me-1" aria-hidden="true"></i>{{ 'Faire planter' | translate }}
            </button>
          </div>
        </section>

        <section [attr.aria-label]="'Ordres reçus' | translate">
          <h4 class="kb-sheet-label">{{ 'Ordres reçus' | translate }}</h4>
          @if (orders().length) {
            <ul class="kb-sheet-orders">
              @for (order of orders(); track order.at + order.name) {
                <li>
                  @if (order.ok) {
                    <i class="bi bi-check-circle text-success" role="img" [attr.aria-label]="'Fait' | translate"></i>
                  } @else {
                    <i class="bi bi-x-circle text-danger" role="img" [attr.aria-label]="'Échec' | translate"></i>
                  }
                  <span class="kb-sheet-name">
                    {{ order.name }}
                    @if (order.detail) { <span class="text-secondary"> · {{ order.detail }}</span> }
                  </span>
                  <span class="small text-secondary text-nowrap">{{ when(order.at) }}</span>
                </li>
              }
            </ul>
          } @else {
            <p class="text-secondary small mb-0">{{ 'Aucun ordre reçu pour l\\'instant. Envoyez-en un depuis Kiwibi.' | translate }}</p>
          }
        </section>
      </div>
    </article>
  `,
})
export class CardSheet {
  readonly card = input.required<CardView>();

  private readonly space = inject(Space);
  private readonly clock = inject(Clock);

  protected readonly busy = signal(false);
  protected readonly problem = signal<string | null>(null);
  /** La valeur d'un curseur pendant qu'on le déplace : la fiche relue ne la fait pas sauter. */
  private readonly dragged = signal<Record<string, number>>({});

  protected readonly icon = computed(() => icons[this.card().profile] ?? 'bi-cpu');
  protected readonly stateText = computed(() => t(states[this.card().state]));
  protected readonly orders = computed(() => this.card().orders.slice(0, shownOrders));
  protected readonly isOn = isOn;

  protected glow(lamp: LampView): string | null {
    const hex = lamp.reachable ? lightOf(lamp.state) : null;
    return hex ? `#${hex}` : null;
  }

  protected lampText(lamp: LampView): string {
    if (!lamp.reachable) return t('Injoignable');
    if (!isOn(lamp.state)) return t('Éteinte');
    const brightness = lamp.state[lightCodes.brightness];
    return brightness ? t('Allumée, {{brightness}} %', { brightness }) : t('Allumée');
  }

  protected step(m: MeasureView): number {
    return 10 ** -m.decimals;
  }

  protected valueOf(m: MeasureView): number {
    return this.dragged()[m.code] ?? m.value;
  }

  protected shown(m: MeasureView): string {
    const number = new Intl.NumberFormat(locale(), { minimumFractionDigits: m.decimals, maximumFractionDigits: m.decimals }).format(this.valueOf(m));
    return m.unit ? `${number}\u00a0${m.unit}` : number;
  }

  protected when(at: string): string {
    return ago(at, this.clock.now());
  }

  protected drag(m: MeasureView, event: Event): void {
    const value = Number((event.target as HTMLInputElement).value);
    this.dragged.update((all) => ({ ...all, [m.code]: value }));
  }

  protected async set(m: MeasureView, event: Event): Promise<void> {
    const value = Number((event.target as HTMLInputElement).value);
    await this.run(() => this.space.measure(this.card().profile, m.code, value));
    this.dragged.update(({ [m.code]: _, ...rest }) => rest);
  }

  protected happen(type: string): Promise<void> {
    return this.run(() => this.space.happen(this.card().profile, type));
  }

  protected touch(touch: Touch): Promise<void> {
    return this.run(() => this.space.touch(this.card().profile, touch));
  }

  private async run(work: () => Promise<void>): Promise<void> {
    this.busy.set(true);
    this.problem.set(null);
    try {
      await work();
    } catch (error) {
      this.problem.set(errorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }
}
