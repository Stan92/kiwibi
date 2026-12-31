import { httpResource } from '@angular/common/http';
import { Component, computed, inject, input } from '@angular/core';
import { Comparison, delayText } from '../core/alerts';
import { Catalog } from '../core/catalog';
import { latest } from '../core/latest';
import { t } from '../core/translation';

/** Ce que le serveur a relu dans les mesures. */
interface RecentChanges {
  largest: number;
  /** L'appareil en cause, quand la règle en regarde plusieurs. */
  deviceName: string | null;
  /** Combien de fois la règle aurait prévenu ; null sans chiffre à essayer. */
  times: number | null;
  days: number;
}

/** De combien une mesure bouge d'habitude, et si la règle aurait prévenu : de quoi choisir un chiffre sans deviner. */
@Component({
  selector: 'kiwibi-recent-change',
  template: `
    @if (text(); as said) {
      <div class="kb-sun mb-3" role="status">
        <i class="bi bi-graph-up" aria-hidden="true"></i>
        <span>{{ said }}</span>
      </div>
    }
  `,
})
export class RecentChange {
  readonly metric = input.required<string>();
  readonly comparison = input.required<Comparison>();
  readonly minutes = input.required<number>();
  readonly threshold = input<number | null>(null);
  /** Un appareil, ou à défaut un lieu et peut-être une de ses pièces. */
  readonly device = input<string | null>(null);
  readonly place = input<string | null>(null);
  readonly room = input<string | null>(null);

  private readonly catalog = inject(Catalog);
  private readonly asked = computed(() => {
    const [device, place, room, threshold] = [this.device(), this.place(), this.room(), this.threshold()];
    if (!this.metric() || (!device && !place)) return undefined;
    return {
      url: '/api/alert-rules/changes',
      params: {
        signal: this.metric(), rises: this.comparison() === 'above', minutes: this.minutes(),
        ...(device ? { device } : { place: place!, ...(room && { room }) }), ...(typeof threshold === 'number' && threshold > 0 && { threshold }),
      },
    };
  });
  private readonly resource = httpResource<RecentChanges | null>(() => this.asked());
  // Une autre mesure, une autre durée : l'ancienne réponse ne vaut plus. Le chiffre, lui, se tape : la phrase attend la suivante.
  private readonly answer = latest(this.resource, computed(() => `${this.device()} ${this.place()} ${this.room()} ${this.metric()} ${this.comparison()} ${this.minutes()}`));

  protected readonly text = computed(() => {
    const [found, delay] = [this.answer(), delayText(this.minutes())];
    if (!found) return this.resource.status() === 'resolved' ? t("Moins d'un jour de mesures : Kiwibi ne peut pas encore dire ce qui est habituel.") : null;
    const device = this.device();
    const size = (value: number) => (device ? this.catalog.of(device) : this.catalog.all()).measure({ metric: this.metric(), value });
    const [value, up, days] = [size(found.largest), this.comparison() === 'above', found.days];
    const past = days > 1 ? t('Ces {{days}} derniers jours', { days }) : t('Depuis hier');
    const said = up ? t('{{past}} : au plus {{value}} de plus en {{delay}}', { past, value, delay }) : t('{{past}} : au plus {{value}} de moins en {{delay}}', { past, value, delay });
    const first = found.deviceName ? t('{{text}} ({{device}}).', { text: said, device: found.deviceName }) : `${said}.`;
    const threshold = this.threshold();
    if (found.times === null || typeof threshold !== 'number') return first;
    const limit = size(threshold);
    return `${first} ${found.times === 0 ? t("Avec {{limit}}, la règle n'aurait pas prévenu.", { limit })
      : found.times === 1 ? t('Avec {{limit}}, la règle aurait prévenu une fois.', { limit })
      : t('Avec {{limit}}, la règle aurait prévenu {{count}} fois.', { limit, count: found.times })}`;
  });
}
