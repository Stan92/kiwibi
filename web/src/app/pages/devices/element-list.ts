import { Component, computed, effect, inject, input, output, signal, untracked, viewChildren } from '@angular/core';
import { BsDropdownModule } from 'ngx-bootstrap/dropdown';
import { Catalog, Order, OrderParameter, Values, valueText } from '../../core/catalog';
import {
  DeviceElement, ElementKind, allName, allows, elementKey, fullIntensity, iconOf, isLamp, isLight, isOn, label, lightCodes, lightOf, modeOf, orderCode,
  readColor, stateWords, swatches,
} from '../../core/elements';
import { Dialogs } from '../../shared/dialogs';
import { ElementNameDialog } from './element-name-dialog';
import { ElementSwapDialog } from './element-swap';
import { Toasts } from '../../core/toasts';
import { OrderControl } from './order-control';
import { TimedLine } from './timed-line';
import { Schedule } from '../../core/schedules';
import { canTime } from '../../core/timed';
import { Favorites } from '../../core/favorites';
import { Session } from '../../core/session';
import { TranslatePipe } from '@ngx-translate/core';
import { t } from '../../core/translation';

/**
 * Ce que l'on vient de choisir pour un élément, montré d'avance : sur la radio, une ampoule peut mettre plusieurs
 * secondes à confirmer. Effacé dès que la carte annonce un autre état : c'est elle qui a raison.
 */
interface Choice {
  /** L'état de l'élément au moment du choix : s'il change, la carte a parlé. */
  base: string;
  values: Values;
  /** Parti, et pas encore confirmé : « à confirmer ». Faux : un curseur que l'on fait glisser, ou un ordre fait. */
  sent: boolean;
}

/** Un ordre parti sans fin annoncée (un autre l'a suivi) n'est plus montré d'avance au-delà de sa durée de validité. */
const pendingAtMost = 100_000;

/** Un ordre sans paramètre du groupe des éléments (« Ajouter une ampoule »), et ce que la carte en dit. */
export interface ElementAction {
  order: Order;
  about: string | null;
}

/** La fin du dernier ordre donné à un élément. */
export interface ElementOutcome {
  id: string;
  element: string;
  ok: boolean;
}

/**
 * Les éléments d'une sorte, une carte chacun, côte à côte : les ampoules d'une passerelle. Les ordres du vocabulaire
 * commun des ampoules ont leur commande sur la carte ; « Renommer » et « Retirer » sont dans son menu. Tout le reste,
 * états et ordres, est dessiné d'après ce que la carte en décrit : un nouveau capteur ne demande rien ici.
 */
@Component({
  selector: 'kiwibi-elements',
  imports: [BsDropdownModule, OrderControl, TimedLine, TranslatePipe],
  templateUrl: './element-list.html',
  host: { '(document:click)': 'outside($event)', '(document:keydown.escape)': 'palette.set(null)' },
})
export class ElementList {
  readonly kind = input.required<ElementKind>();
  private readonly lines = viewChildren(TimedLine);
  readonly elements = input.required<DeviceElement[]>();
  readonly locked = input(false);
  readonly disabled = input(false);
  /** La fin des derniers ordres donnés : un seul, ou un par élément s'ils les visaient tous. */
  readonly outcomes = input<readonly ElementOutcome[]>([]);
  /** Montrés à côté du titre ; chacun s'envoie après confirmation, avec ce que la carte en dit. */
  readonly actions = input<ElementAction[]>([]);
  /** Envoie l'ordre. Rend faux s'il n'est pas parti. */
  readonly send = input.required<(order: Order, data: Values) => Promise<boolean>>();
  /** Envoie le même ordre à plusieurs éléments. Rend ceux pour qui il n'est pas parti. */
  readonly sendAll = input.required<(order: Order, value: string, elements: DeviceElement[]) => Promise<string[]>>();
  /** Ce qui est donné pour une durée sur cet appareil : la fin prévue de chaque réglage. */
  readonly ends = input<Schedule[]>([]);
  /** Envoie un ordre pour une durée ; une erreur reste dans sa fenêtre. */
  readonly sendFor = input.required<(order: Order, data: Values, minutes: number) => Promise<unknown>>();
  readonly endsChanged = output();
  /** L'appareil qui porte ces éléments, pour les garder en favoris. */
  readonly deviceId = input.required<string>();
  protected readonly favorites = inject(Favorites);
  protected readonly session = inject(Session);

  private readonly dialogs = inject(Dialogs);
  private readonly toasts = inject(Toasts);
  private readonly catalog = inject(Catalog);

  protected readonly text = {
    of: (order: string, name: string) => t('{{order}} : {{name}}', { order, name }),
    more: (name: string) => t('Autres actions : {{name}}', { name }),
    change: (order: string, name: string) => t('{{order}} : {{name}}, changer', { order, name }),
    color: (name: string) => t('Couleur de {{name}}', { name }),
  };

  protected readonly codes = lightCodes;
  protected readonly swatches = swatches;
  protected readonly isLight = isLight;
  protected readonly valueText = valueText;

  /** Les ordres de la sorte, sous le code que Kiwibi connaît : « light.on ». */
  private readonly orders = computed(() => new Map(this.kind().orders.map((o) => [o.code, { ...o, code: orderCode(this.kind().kind, o.code) }])));
  private readonly chosen = signal<Record<string, Choice>>({});
  protected readonly lamps = computed(() => isLamp(this.kind()));
  protected readonly icon = (lit: boolean) => iconOf(this.kind(), this.catalog.categories(), lit);
  /** Le titre de la liste : le groupe de la sorte, « Ampoules ». */
  protected readonly heading = computed(() => this.kind().group ?? this.kind().name);

  protected readonly rows = computed(() => {
    const chosen = this.chosen();
    return this.elements().map((element) => {
      const choice = chosen[element.id];
      const ahead = !!choice && choice.base === JSON.stringify(element.state);
      const state = ahead ? { ...element.state, ...choice.values } : element.state;
      const order = (code: string) => (allows(element, code) ? this.orders().get(code) ?? null : null);
      const light = lightOf(state);
      // Ce qui se donne pour une durée, avec sa valeur en vigueur : celle d'une ampoule est rangée sous « on », pas « light.on ».
      const timed = [lightCodes.on, lightCodes.brightness, lightCodes.white, lightCodes.color]
        .map(order).filter((o): o is Order => !!o && canTime(o));
      const current = Object.fromEntries(timed.map((o) => {
        const value = element.state?.[o.code.split('.')[1]];
        return [o.code, value === undefined ? null : { [o.parameters[0].code]: value }];
      }));
      // Ce que Kiwibi ne connaît pas d'avance : dessiné comme un ordre de la carte, avec sa valeur en vigueur.
      const others = this.kind().orders.filter((o) => !Object.values(lightCodes).includes(o.code)).map((o) => order(o.code)).filter((o) => !!o);
      return {
        others,
        // Une ampoule va et vient : injoignable, elle garde ses réglages, grisés. Un capteur perdu garde son dernier état en mots.
        dimmed: element.reachable === false && this.lamps(),
        settings: Object.fromEntries(Object.entries(element.state ?? {}).map(([code, value]) => [orderCode(this.kind().kind, code), value])),
        give: (given: Order, data: Values) => this.send()(given, { ...data, [elementKey]: element.id }),
        alerts: stateWords(this.kind(), state).alerts,
        timed, current,
        element, state, light,
        name: label(element, this.kind().name),
        lost: element.reachable === false,
        on: order(lightCodes.on), brightness: order(lightCodes.brightness), white: order(lightCodes.white),
        color: order(lightCodes.color), rename: order(lightCodes.name), remove: order(lightCodes.remove),
        mode: modeOf(state),
        pending: ahead && choice.sent,
        text: this.textOf(state),
      };
    });
  });
  protected readonly allName = computed(() => allName(this.kind()));
  /** Tout allumer ou éteindre, dès qu'il y en a deux. Ceux que la carte ne joint plus ne recevraient rien : ils sont laissés de côté. */
  protected readonly together = computed(() => {
    const able = this.rows().filter((row) => row.on);
    return able.length > 1 ? { order: able[0].on!, those: able.filter((row) => !row.lost).map((row) => row.element) } : null;
  });

  /** Le choix de couleur ouvert, et de quel côté : au-dessus s'il manque de place en dessous. */
  protected readonly palette = signal<{ id: string; up: boolean; start: boolean } | null>(null);

  constructor() {
    // Un ordre fini. Fait : ce qui était montré d'avance reste, sans « à confirmer », jusqu'à ce que la carte annonce
    // le nouvel état. Refusé : la carte reprend son dernier état connu.
    let handled: ReadonlySet<string> = new Set();
    effect(() => {
      const outcomes = this.outcomes();
      const fresh = outcomes.filter((one) => !handled.has(one.id));
      handled = new Set(outcomes.map((one) => one.id));
      untracked(() => fresh.forEach(({ element, ok }) => {
        if (!ok) return this.forget(element);
        this.chosen.update((all) => (all[element] ? { ...all, [element]: { ...all[element], sent: false } } : all));
      }));
    });
  }

  /** « Allumée · 80 % · 2 700 K ». Ce que l'on ignore est omis. La ligne ne se coupe qu'après un « · », jamais dans « 80 % ». */
  private textOf(state: Values | null): string {
    if (!state || !Object.keys(state).length) return t('État pas encore connu');
    const on = this.orders().get(lightCodes.on);
    const words = [on && state[lightCodes.on] ? (isOn(state) ? on.name : t('Éteinte')) : ''];
    for (const code of [lightCodes.brightness, lightCodes.white]) {
      const parameter = this.orders().get(code)?.parameters[0];
      if (parameter && state[code]) words.push(valueText(parameter, state[code]));
    }
    if (state[lightCodes.color]) words.push(this.orders().get(lightCodes.color)?.name.toLowerCase() ?? '');
    const described = stateWords(this.kind(), state);
    words.push(...described.words);
    if (!words.some(Boolean) && !described.alerts.length) return t('État pas encore connu');
    return words.filter(Boolean).map((word) => word.replaceAll(' ', '\u00a0')).join('\u00a0· ');
  }

  protected endsOf(element: string): Schedule[] {
    return this.ends().filter((end) => end.data[elementKey] === element);
  }

  /** La durée limitée d'un élément, s'il a un réglage à mettre pour un temps et que rien n'est déjà en cours. */
  protected lasting(element: string): TimedLine | null {
    if (this.locked() || this.endsOf(element).length) return null;
    return this.lines().find((line) => line.element() === element && line.available().length) ?? null;
  }

  protected parameter(order: Order): OrderParameter {
    return order.parameters[0];
  }

  /** Un curseur que l'on fait glisser : sa valeur s'affiche, rien ne part encore. */
  protected slide(element: DeviceElement, code: string, value: string): void {
    this.choose(element, code, value, false);
  }

  protected async apply(element: DeviceElement, order: Order, value: string): Promise<void> {
    const code = order.code.split('.')[1];
    this.choose(element, code, value, true);
    if (!(await this.send()(order, { value, [elementKey]: element.id }))) this.forget(element.id);
  }

  protected toggle(element: DeviceElement, order: Order, on: boolean): Promise<void> {
    return this.apply(element, order, on ? 'on' : 'off');
  }

  protected async toggleAll(order: Order, elements: DeviceElement[], value: 'on' | 'off'): Promise<void> {
    elements.forEach((element) => this.choose(element, lightCodes.on, value, true));
    (await this.sendAll()(order, value, elements)).forEach((id) => this.forget(id));
  }

  protected async tint(element: DeviceElement, order: Order, value: string): Promise<void> {
    const color = readColor(value);
    this.palette.set(null);
    if (color) await this.apply(element, order, fullIntensity(color));
  }

  protected showPalette(id: string, trigger: HTMLElement): void {
    if (this.palette()?.id === id) return this.palette.set(null);
    // La fenêtre fait environ 15 rem de côté : elle s'ouvre là où elle a la place.
    const place = trigger.getBoundingClientRect();
    this.palette.set({ id, up: place.bottom + 240 > window.innerHeight, start: place.right < 260 });
  }

  /** Un clic ailleurs que dans le choix de couleur, ou que sur le rond qui l'ouvre, le referme. */
  protected outside(event: Event): void {
    const target = event.target as HTMLElement | null;
    if (this.palette() && !target?.closest('.kb-palette, .kb-tint')) this.palette.set(null);
  }

  protected act({ order, about }: ElementAction): Promise<unknown> {
    const go = () => this.send()({ ...order, warning: null }, {});
    const text = [about, order.warning].filter(Boolean).join(' ') || t('{{name}} ?', { name: order.name });
    return this.dialogs.confirm(order.name, text, order.name, go);
  }

  protected async rename(row: { element: DeviceElement; name: string; rename: Order | null }): Promise<void> {
    const order = row.rename!;
    await this.dialogs.open(ElementNameDialog, {
      heading: t('Renommer « {{name}} »', { name: row.name }),
      name: row.element.name,
      max: order.parameters[0]?.max ?? 40,
      action: (value: string) => this.send()(order, { value, [elementKey]: row.element.id }),
    });
  }

  /** Une autre du même genre, derrière la même carte, qui peut prendre sa place. */
  protected others(id: string): boolean {
    return this.elements().some((element) => element.id !== id);
  }

  protected async replace(row: { element: DeviceElement; name: string; on: Order | null }): Promise<void> {
    const order = row.on;
    const dialog = await this.dialogs.open(ElementSwapDialog, {
      device: this.deviceId(), element: row.element.id, name: row.name,
      states: Object.fromEntries(this.elements().map((e) => [e.id, e.reachable === false ? undefined : e.state?.[lightCodes.on]])),
      light: order && !this.disabled() ? (id: string, value: string) => this.send()(order, { value, [elementKey]: id }) : null,
    });
    if (!dialog.done) return;
    this.toasts.success(dialog.renamed || !row.element.name
      ? t('« {{name}} » : remplacement fait', { name: row.name })
      : t('« {{name}} » : remplacement fait. La carte n\'a pas repris le nom, à donner par « Renommer ».', { name: row.name }));
  }

  protected async remove(row: { element: DeviceElement; name: string; remove: Order | null }): Promise<void> {
    const order = row.remove!;
    const go = () => this.send()({ ...order, warning: null }, { [elementKey]: row.element.id });
    await this.dialogs.confirm(t('{{order}} « {{name}} »', { order: order.name, name: row.name }), order.warning ?? t('« {{name}} » sera retiré.', { name: row.name }), order.name, go);
  }

  private choose(element: DeviceElement, code: string, value: string, sent: boolean): void {
    const base = JSON.stringify(element.state);
    const previous = this.chosen()[element.id]?.base === base ? this.chosen()[element.id].values : {};
    const values: Values = { ...previous, [code]: value };
    // Blanc ou couleur : choisir l'un efface l'autre.
    if (code === lightCodes.white) values[lightCodes.color] = '';
    if (code === lightCodes.color) values[lightCodes.white] = '';
    const choice: Choice = { base, values, sent };
    this.chosen.update((all) => ({ ...all, [element.id]: choice }));
    if (sent) setTimeout(() => this.chosen()[element.id] === choice && this.forget(element.id), pendingAtMost);
  }

  private forget(id: string): void {
    this.chosen.update(({ [id]: _, ...others }) => others);
  }
}
