import { HttpClient, httpResource } from '@angular/common/http';
import { Injectable, computed, effect, inject, linkedSignal, signal, untracked } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Catalog, Order, settingOf } from '../../core/catalog';
import { Clock } from '../../core/clock';
import { Ahead } from '../../core/ahead';
import { bulbOf, iconOf } from '../../core/elements';
import { errorMessage } from '../../core/errors';
import { Favorite, Favorites } from '../../core/favorites';
import { Home, HomeDevice, RoomCard, ThingInRoom } from '../../core/home';
import {
  HomeGroup, HomeLayout, HomeSize, HomeWidget, Offers, allGroups, capped, groupOf, keyOfWidget, maxWidgets, resolve,
} from '../../core/home-layout';
import { latest } from '../../core/latest';
import { Device, DeviceEvent, Page } from '../../core/models';
import { Modes } from '../../core/modes';
import { Park } from '../../core/park';
import { reloader } from '../../core/refresh';
import { Rooms, iconOfRoom } from '../../core/rooms';
import { Scenes, lookOf } from '../../core/scenes';
import { Session } from '../../core/session';
import { Toasts } from '../../core/toasts';
import { t } from '../../core/translation';

/** Un widget en mots : son nom, une précision, son icône. */
export interface Described {
  name: string;
  text: string;
  icon: string;
}

/** Un réglage trop haut pour un widget : un message, un dessin, un formulaire. Il s'ouvre dans une fenêtre. */
export const isTall = (order: Order, one: Favorite): boolean =>
  order.parameters.length > 1 || order.parameters.some((p) => p.kind !== 'switch' && p.kind !== 'choice' && (p.kind !== 'number' || p.min === null || p.max === null))
  || (order.parameters.length === 1 && order.parameters[0].choices.length > 3 && !settingOf(order, one.state));

/** Ce qui s'allume : un appareil, ou une ampoule de sa carte. */
export const keyOfSwitch = (device: string, element?: string | null) => `${device}/${element ?? ''}`;

/** Allumé ou non, d'après la carte ; null : elle ne l'a pas dit. */
export const stateOfThing = (one: ThingInRoom): boolean | null => (one.element ? read(one.element.state?.['on']) : one.on);
export const stateOfFavorite = (one: Favorite): boolean | null => read(one.elementId ? one.element?.state?.['on'] : one.state['switch']);
const read = (value: string | undefined): boolean | null => (value === undefined ? null : value === 'on');

/** S'allume et s'éteint : un interrupteur suffit. */
export const isSwitch = (order: Order): boolean => order.code === 'switch' && order.parameters.length === 1;

/**
 * L'accueil d'une personne : ce que le serveur en dit, les widgets qui peuvent s'y mettre, ceux qu'elle a choisis, et le
 * choix en cours pendant « Personnaliser ». À fournir par la page d'accueil.
 */
@Injectable()
export class HomeBoard {
  private readonly catalog = inject(Catalog);
  private readonly clock = inject(Clock);
  private readonly favorites = inject(Favorites);
  private readonly http = inject(HttpClient);
  private readonly modes = inject(Modes);
  private readonly park = inject(Park);
  private readonly rooms = inject(Rooms);
  private readonly scenes = inject(Scenes);
  private readonly session = inject(Session);
  private readonly toasts = inject(Toasts);

  private readonly resource = httpResource<Home>(() => '/api/dashboard');
  readonly home = latest(this.resource);
  readonly failed = computed(() => !!this.resource.error());
  /** Une relecture demandée pendant une autre est refaite ensuite : les premiers pas suivent chaque étape. */
  readonly reload = reloader(this.resource);

  /** Les trois derniers événements d'aujourd'hui. Minuit à l'heure de la personne : la page laissée ouverte change de jour seule. */
  private readonly today = computed(() => new Date(this.clock.now()).setHours(0, 0, 0, 0));
  // À part : la liste des widgets est refaite à chaque lecture, pas cette réponse.
  private readonly dated = computed(() => !!this.home() && this.widgets().some((w) => w.kind === 'today'));
  private readonly recent = httpResource<Page<DeviceEvent>>(() => (this.dated()
    ? { url: '/api/events', params: { page: 1, size: 3, from: new Date(this.today()).toISOString() } } : undefined));
  readonly events = latest(this.recent);
  readonly eventsFailed = computed(() => !!this.recent.error());
  readonly reloadEvents = reloader(this.recent);

  /** Ce que l'on vient d'allumer : une lampe en favori et dans sa pièce change aux deux endroits à la fois. */
  readonly ahead = new Ahead(() => {
    const all = new Map<string, (boolean | null)[]>();
    const note = (key: string, state: boolean | null) => all.set(key, [...(all.get(key) ?? []), state]);
    for (const one of this.favorites.all()) note(keyOfSwitch(one.deviceId, one.elementId), stateOfFavorite(one));
    for (const one of (this.home()?.rooms ?? []).flatMap((card) => card.things)) note(keyOfSwitch(one.deviceId, one.element?.id), stateOfThing(one));
    return all;
  });

  /** L'accueil en vigueur ; celui que l'on vient d'enregistrer, sans attendre la relecture. */
  private readonly layout = linkedSignal<HomeLayout | null>(() => this.home()?.layout ?? null);
  /** « Personnaliser » : le choix en cours. Rien n'est gardé avant « Terminé ». */
  private readonly draft = signal<HomeLayout | null>(null);
  readonly editing = signal(false);
  readonly saving = signal(false);

  // Tous les appareils, pour choisir une mesure ou une caméra : lus seulement si l'on compose.
  private readonly wanted = signal(false);
  private readonly offered = latest(httpResource<Device[]>(() => (this.wanted() ? '/api/map/devices' : undefined)));
  readonly devices = computed(() => this.offered() ?? []);
  private readonly known = computed(() => new Map<string, HomeDevice>([
    ...this.devices().map((d) => [d.id, d] as const), ...(this.home()?.devices ?? []).map((d) => [d.id, d] as const),
  ]));
  device(id: string | null | undefined): HomeDevice | undefined {
    return this.known().get(id ?? '');
  }

  /** Chaque liste est lue, ou a échoué : avant, les widgets arriveraient l'un après l'autre et se pousseraient. */
  readonly settled = computed(() => !!this.home() && !!this.park.places()
    && (this.favorites.list.hasValue() || !!this.favorites.list.error())
    && (!!this.scenes.all() || this.scenes.failed()) && (!!this.rooms.all() || this.rooms.failed())
    && (!!this.modes.all() || this.modes.failed() || !!this.session.assistance()));
  /** Tout est vraiment lu : sinon, enregistrer oublierait ce qu'une panne a caché. Un collaborateur en assistance ne compose rien. */
  readonly mayEdit = computed(() => !this.session.assistance() && !!this.home() && !!this.park.places()
    && this.favorites.list.hasValue() && !!this.scenes.all() && !!this.rooms.all() && !!this.modes.all());

  readonly several = computed(() => (this.park.places()?.length ?? 0) > 1);
  /** Plusieurs lieux : on dit lequel. */
  placeOf(id: string): string {
    return this.several() ? this.park.placeName(id) : '';
  }
  private readonly rank = computed(() => new Map((this.park.places() ?? []).map((p, index) => [p.id, index])));
  readonly placed = computed(() => (this.park.places() ?? []).filter((p) => p.position));

  /** Ce que chaque groupe propose, dans l'ordre de l'accueil d'origine. */
  readonly offers = computed((): Offers => {
    const rank = this.rank();
    const at = (id: string) => rank.get(id) ?? 0;
    const name = (card: RoomCard) => this.rooms.find(card.roomId)?.name ?? '';
    const scenes = (this.scenes.all() ?? []).filter((s) => rank.has(s.placeId)).sort((a, b) => at(a.placeId) - at(b.placeId));
    return {
      modes: this.modes.used().map((one) => ({ kind: 'mode', size: 4, placeId: one.placeId })),
      scenes: scenes.map((one) => ({ kind: 'scene', size: 1, id: one.id })),
      favorites: this.favorites.all().map((one) => ({ kind: 'favorite', size: this.sizeOf(one), id: one.id })),
      // Les lieux qui ont des pièces d'abord ; ce qui n'est pas rangé à la fin de son lieu.
      rooms: (this.home()?.rooms ?? []).filter((c) => rank.has(c.placeId)).sort((a, b) =>
        +!this.split(a) - +!this.split(b) || at(a.placeId) - at(b.placeId) || +!a.roomId - +!b.roomId || name(a).localeCompare(name(b)))
        .map((one) => ({ kind: 'room', size: 1, id: one.roomId, placeId: one.placeId })),
    };
  });

  /** Les widgets à l'écran. Hors de « Personnaliser », une tuile invite à créer la première ambiance. */
  readonly widgets = computed((): HomeWidget[] => {
    if (this.editing()) return capped(resolve(this.draft(), this.offers(), (w) => !!this.describe(w)));
    const offers = this.offers();
    const inviting = this.session.canManage() && this.scenes.all()?.length === 0;
    return capped(resolve(this.layout(), inviting ? { ...offers, scenes: [{ kind: 'new-scene', size: 4 }] } : offers, (w) => !!this.describe(w)));
  });
  /** Ce qui ne tient pas : l'accueil s'arrête à un nombre raisonnable. */
  readonly left = computed(() => resolve(this.editing() ? this.draft() : this.layout(), this.offers(), (w) => !!this.describe(w)).length - maxWidgets);
  readonly follows = computed((): readonly HomeGroup[] => this.draft()?.follows ?? allGroups);

  constructor() {
    // Une carte qui se décrit elle-même : son vocabulaire est relu s'il a changé.
    effect(() => {
      const list = [
        ...this.favorites.all().map((f) => ({ id: f.deviceId, contractAt: f.contractAt })),
        ...[...(this.home()?.rooms ?? [])].flatMap((c) => c.things).map((one) => ({ id: one.deviceId, contractAt: one.contractAt })),
        ...[...this.known().values()].map(({ id, contractAt }) => ({ id, contractAt })),
      ];
      if (list.length) untracked(() => this.catalog.follow(list));
    });
  }

  /** Null : ce qu'il montre n'existe plus, ou ne se voit plus. */
  describe(widget: HomeWidget): Described | null {
    const place = widget.placeId ? this.placeOf(widget.placeId) : '';
    switch (widget.kind) {
      case 'mode':
        return this.modes.uses(widget.placeId) ? { name: place ? `${t('Mode de la maison')} · ${place}` : t('Mode de la maison'), text: t('Présent, Absent, Nuit ou Vacances'), icon: 'bi-house-heart' } : null;
      case 'scene': {
        const scene = this.scenes.find(widget.id);
        return scene ? { name: scene.name, text: [t('Ambiance'), this.placeOf(scene.placeId)].filter(Boolean).join(' · '), icon: lookOf(scene.icon).icon } : null;
      }
      case 'favorite': {
        const one = this.favorites.all().find((f) => f.id === widget.id);
        return one ? this.favorite(one) : null;
      }
      case 'room': {
        const card = this.card(widget);
        return card ? this.room(card) : null;
      }
      case 'weather': {
        const where = this.placed().find((p) => p.id === widget.placeId);
        return where ? { name: this.placed().length > 1 ? `${t('Météo')} · ${where.name}` : t('Météo'), text: t("Aujourd'hui et demain"), icon: 'bi-cloud-sun' } : null;
      }
      case 'value':
      case 'chart': {
        const device = this.device(widget.deviceId);
        if (!device) return null;
        const measure = this.catalog.of(device.id).name(widget.metric!);
        return widget.kind === 'value' ? { name: `${device.name} · ${measure}`, text: t('En grand'), icon: 'bi-123' }
          : { name: `${device.name} · ${measure}`, text: t('La courbe, sur 24 heures'), icon: 'bi-graph-up' };
      }
      case 'photo': {
        const device = this.device(widget.deviceId);
        return device ? { name: device.name, text: t('Dernière photo'), icon: 'bi-camera' } : null;
      }
      case 'map':
        return this.placed().length ? { name: t('La carte'), text: t('Mes lieux, et ceux à regarder'), icon: 'bi-map' } : null;
      case 'today':
        return { name: t("Aujourd'hui"), text: t("Ce qui s'est passé"), icon: 'bi-clock-history' };
      case 'faults':
        return { name: t('Matériel en défaut'), text: t('Ce qui est en panne en ce moment'), icon: 'bi-tools' };
      case 'new-scene':
        return { name: t('Créer une ambiance'), text: '', icon: 'bi-plus-lg' };
    }
  }

  card(widget: HomeWidget): RoomCard | undefined {
    return this.home()?.rooms.find((c) => c.placeId === widget.placeId && (c.roomId ?? null) === (widget.id ?? null));
  }

  /** « Salon » ; sans pièce : « Sans affectation », ou le nom du lieu s'il n'a pas de pièces. */
  room(card: RoomCard): Described {
    const room = this.rooms.find(card.roomId);
    const split = this.split(card);
    return {
      name: room?.name ?? (split ? t('Sans affectation') : this.park.placeName(card.placeId)), text: split ? this.placeOf(card.placeId) : '',
      icon: room ? iconOfRoom(room) : split ? 'bi-question-circle' : 'bi-geo-alt',
    };
  }

  favorite(one: Favorite): Described {
    const place = this.park.placeName(one.placeId);
    if (one.elementId === null) {
      const what = this.catalog.of(one.deviceId).order(one.type)?.name ?? one.type;
      return { name: t('{{device}} : {{what}}', { device: one.deviceName, what }), text: place, icon: one.kind.icon };
    }
    const kind = this.catalog.contractOf(one.deviceId)?.kinds?.find((k) => k.kind === one.type);
    if (!kind || !one.element) return { name: one.deviceName, text: place, icon: 'bi-question-circle' };
    return { name: bulbOf(kind, one.element).name, text: place, icon: iconOf(kind, this.catalog.categories(), false) };
  }

  edit(): void {
    this.wanted.set(true);
    this.draft.set(this.layout());
    this.editing.set(true);
  }

  cancel(): void {
    this.editing.set(false);
  }

  /** « Revenir à l'accueil d'origine ». */
  reset(): void {
    this.draft.set(null);
  }

  has(widget: HomeWidget): boolean {
    return this.widgets().some((w) => keyOfWidget(w) === keyOfWidget(widget));
  }

  /** Faux s'il n'y a plus de place. */
  add(widget: HomeWidget): boolean {
    if (this.has(widget)) return true;
    if (this.widgets().length >= maxWidgets) return false;
    this.change([...this.widgets(), widget]);
    return true;
  }

  /** Retiré : son groupe n'est plus suivi en entier, sinon il reviendrait. */
  remove(widget: HomeWidget): void {
    const group = groupOf(widget.kind);
    this.change(this.widgets().filter((w) => keyOfWidget(w) !== keyOfWidget(widget)), this.follows().filter((g) => g !== group));
  }

  resize(widget: HomeWidget, size: HomeSize): void {
    this.change(this.widgets().map((w) => (w === widget ? { ...w, size } : w)));
  }

  /** Met ce widget à la place « to ». */
  move(key: string, to: number): void {
    const all = this.widgets();
    const from = all.findIndex((w) => keyOfWidget(w) === key);
    if (from < 0 || from === to) return;
    const rest = all.filter((_, index) => index !== from);
    this.change([...rest.slice(0, to), all[from], ...rest.slice(to)]);
  }

  /** « Tous, et les prochains ». */
  follow(group: HomeGroup, on: boolean): void {
    this.change(this.widgets(), on ? [...this.follows(), group] : this.follows().filter((g) => g !== group));
  }

  async finish(): Promise<void> {
    const draft = this.draft() && { widgets: this.widgets(), follows: [...this.follows()] };
    this.saving.set(true);
    try {
      await firstValueFrom(draft ? this.http.put('/api/me/home', draft) : this.http.delete('/api/me/home'));
      this.layout.set(draft);
      this.editing.set(false);
      this.reload();
    } catch (error) {
      this.toasts.failure(errorMessage(error));
    } finally {
      this.saving.set(false);
    }
  }

  private change(widgets: HomeWidget[], follows: readonly HomeGroup[] = this.follows()): void {
    this.draft.set({ widgets, follows: [...follows] });
  }

  /** Ce lieu a des pièces : un widget pour chacune. */
  private split(card: RoomCard): boolean {
    return this.rooms.in(card.placeId).length > 0;
  }

  /** Un curseur ou un choix demande deux colonnes ; un interrupteur ou un bouton, une. */
  private sizeOf(one: Favorite): HomeSize {
    const order = one.elementId === null ? this.catalog.of(one.deviceId).order(one.type) : undefined;
    return order?.parameters.length && !isSwitch(order) && !isTall(order, one) ? 2 : 1;
  }
}
