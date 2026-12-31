import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, input, output, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { CatalogContent, Order, Values, deviceWords, summary } from '../../core/catalog';
import { bulbOf, elementKey, iconOf, isLight, lightOf } from '../../core/elements';
import { errorMessage } from '../../core/errors';
import { t } from '../../core/translation';
import { WallButtonView } from '../../core/walls';
import { OrderControl } from '../devices/order-control';

/** Ce qu'un bouton dit après un appui : envoyé, ou pourquoi pas. */
export interface WallSaid {
  text: string;
  failed: boolean;
}

/**
 * Un bouton de l'écran : un réglage ou un bouton d'appareil, commandé comme sur sa page, ou une ampoule et son
 * interrupteur. Chaque appui part vers « /api/wall/buttons/{index} » : le serveur n'accepte que l'ordre de ce bouton.
 */
@Component({
  selector: 'kiwibi-wall-button',
  imports: [OrderControl, TranslatePipe],
  template: `
    @let row = view();
    <article class="kb-wall-tile kb-wall-button" [class.kb-wall-dim]="!row.one.online">
      <h3>{{ row.title }}</h3>
      @if (!row.one.online) {
        <div class="kb-wall-metric mb-2">{{ 'Hors ligne' | translate }}</div>
      }
      @if (row.order; as order) {
        <kiwibi-order [order]="order" [device]="row.one.deviceId" [state]="row.one.state" [disabled]="busy() || !row.one.online" [send]="row.send" />
      } @else if (row.bulb; as bulb) {
        <div class="d-flex align-items-center gap-3">
          <span
            class="kb-bulb" [class.lit]="bulb.light" [class.on-dark]="bulb.light && !isLight(bulb.light)"
            [style.background-color]="bulb.light ? '#' + bulb.light : null" aria-hidden="true"
          ><i class="bi" [class]="bulb.icon"></i></span>
          <span class="flex-grow-1 kb-wall-metric">
            {{ bulb.text }}
            @for (alert of bulb.alerts; track alert) {
              <span class="kb-lamp-lost"><i class="bi bi-exclamation-triangle" aria-hidden="true"></i>{{ alert }}</span>
            }
          </span>
          @if (bulb.on; as on) {
            <div class="form-check form-switch m-0 kb-wall-switch">
              <input
                #switcher type="checkbox" role="switch" class="form-check-input" [checked]="bulb.lit"
                [disabled]="busy() || !row.one.online || bulb.lost" [attr.aria-label]="row.title"
                (change)="row.send(on, { value: switcher.checked ? 'on' : 'off' }, switcher.checked ? lit(bulb.name) : unlit(bulb.name))"
              />
            </div>
          }
        </div>
      } @else {
        <div class="kb-wall-metric">{{ "Ce bouton n'existe plus sur l'appareil." | translate }}</div>
      }
    </article>
  `,
})
export class WallButton {
  private readonly http = inject(HttpClient);
  /** L'adresse des boutons : un invité de passage a la sienne. */
  readonly base = input('/api/wall/buttons');
  readonly one = input.required<WallButtonView>();
  readonly catalog = input.required<CatalogContent | null | undefined>();
  /** Une commande est partie, ou a été refusée : l'écran le dit, et relit son état. */
  readonly said = output<WallSaid>();

  protected readonly isLight = isLight;
  protected readonly lit = (bulb: string) => t('{{bulb}} : allumée', { bulb });
  protected readonly unlit = (bulb: string) => t('{{bulb}} : éteinte', { bulb });
  protected readonly busy = signal(false);

  protected readonly view = computed(() => {
    const content = this.catalog();
    const one = this.one();
    if (one.elementId === null) {
      const order = deviceWords(content, one.deviceId).order(one.type) ?? null;
      const send = (order: Order, data: Values) => this.send(one, order, data);
      return { one, send, order, bulb: null, title: t('{{device}} : {{what}}', { device: one.deviceName, what: order?.name ?? one.type }) };
    }
    const kind = content?.contracts?.[one.deviceId]?.kinds?.find((k) => k.kind === one.type);
    const bulb = kind && one.element
      ? { ...bulbOf(kind, one.element), icon: iconOf(kind, content?.categories ?? [], !!lightOf(one.element.state)) } : null;
    return {
      one, order: null, bulb, title: bulb?.name ?? one.deviceName,
      send: (order: Order, data: Values, text?: string) => this.send(one, order, { ...data, [elementKey]: one.elementId! }, text),
    };
  });

  /** « Home · Radio : Activé » ; une ampoule dit elle-même ce qu'elle devient : « Salon : éteinte ». */
  private async send(one: WallButtonView, order: Order, data: Values, text?: string): Promise<boolean> {
    if (this.busy()) return false;
    this.busy.set(true);
    const values = summary(order, data);
    const what = text ?? `${one.deviceName} · ${values ? t('{{order}} : {{values}}', { order: order.name, values }) : order.name}`;
    try {
      await firstValueFrom(this.http.post(`${this.base()}/${one.index}`, { type: order.code, data }));
      this.said.emit({ text: t('Envoyé : {{what}}', { what }), failed: false });
      return true;
    } catch (error) {
      this.said.emit({ text: t('{{order}} : {{reason}}', { order: order.name, reason: errorMessage(error) }), failed: true });
      return false;
    } finally {
      this.busy.set(false);
    }
  }
}
