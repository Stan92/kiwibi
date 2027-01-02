import { httpResource } from '@angular/common/http';
import { Component, computed, effect, inject, input, linkedSignal, signal, untracked } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { MenuAction, MoreMenu } from '../../shared/more-menu';
import { Clock } from '../../core/clock';
import { Catalog } from '../../core/catalog';
import { ago, stateOf } from '../../core/format';
import { latest } from '../../core/latest';
import { Folded } from '../../core/folded';
import { Live } from '../../core/live';
import { Device, DeviceList } from '../../core/models';
import { DeviceElement, bulbOf, iconOf } from '../../core/elements';
import { Park } from '../../core/park';
import { refreshOnChange } from '../../core/refresh';
import { Rooms, iconOfRoom } from '../../core/rooms';
import { Session } from '../../core/session';
import { Band } from '../../shared/band';
import { Fold } from '../../shared/fold';
import { Pager } from '../../shared/pager';
import { SearchBox } from '../../shared/search-box';
import { Tab, TabBar } from '../../shared/tab-bar';
import { Tidy } from '../rooms/tidy';
import { CompatibleActions } from '../compatible/compatible-actions';
import { SensorActions } from '../sensors/sensor-actions';
import { SensorList } from '../sensors/sensor-list';
import { Sensors } from '../../core/sensors';
import { Homes } from '../../core/homes';
import { MachineBoxes } from '../../core/machines';
import { DeviceActions } from './device-actions';
import { TranslatePipe } from '@ngx-translate/core';
import { t } from '../../core/translation';

const states = ['all', 'online', 'offline'] as const;
type State = (typeof states)[number];

@Component({
  imports: [Band, Fold, MoreMenu, Pager, RouterLink, SearchBox, SensorList, TabBar, Tidy, TranslatePipe],
  templateUrl: './devices.html',
})
export class Devices {
  /** La rubrique ouverte (« ?tab=rooms ») : la liste, le rangement par pièce, ou les capteurs à qualifier. */
  readonly tab = input<string>();
  /** Le lieu choisi, gardé dans l'adresse : l'écran des lieux y renvoie. */
  readonly place = input<string>();
  /** La pièce choisie, elle aussi dans l'adresse. */
  readonly room = input<string>();
  /** L'état demandé par le tableau de bord. */
  readonly status = input<string>();

  private readonly router = inject(Router);
  protected readonly actions = inject(DeviceActions);
  private readonly clock = inject(Clock);
  private readonly catalog = inject(Catalog);
  private readonly folded = inject(Folded);
  protected readonly park = inject(Park);
  protected readonly rooms = inject(Rooms);
  protected readonly session = inject(Session);
  protected readonly sensors = inject(Sensors);
  protected readonly homes = inject(Homes);
  private readonly boxes = inject(MachineBoxes);
  protected readonly sensorActions = inject(SensorActions);

  protected readonly tabs = computed<readonly Tab[]>(() => [
    { code: 'list', name: t('Liste'), icon: 'bi-list-ul' },
    ...(this.park.deviceCount() || this.tab() === 'rooms' ? [{ code: 'rooms', name: t('Rangement'), icon: 'bi-house-gear' }] : []),
    ...(this.waiting() ? [{ code: 'sensors', name: t('À qualifier'), icon: 'bi-question-circle', count: this.waiting() }] : []),
  ]);
  /** Les capteurs du commerce que Kiwibi ne sait pas encore lire : leur onglet n'existe que s'il y en a. */
  protected readonly waiting = computed(() => this.sensors.all()?.length ?? 0);
  /** Ranger est réservé à ceux qui gèrent : les autres n'ont que la liste, sans onglets. */
  protected readonly active = computed(() =>
    this.tab() === 'rooms' && this.session.canManage() ? 'rooms' : this.tab() === 'sensors' && this.waiting() ? 'sensors' : 'list');
  protected readonly tabbed = computed(() => this.active() !== 'list' || !!this.waiting() || (this.session.canManage() && !!this.park.deviceCount()));

  protected open(tab: string): void {
    // La liste se relit : des appareils ont pu changer de pièce.
    if (tab === 'list') this.resource.reload();
    void this.router.navigate([], { queryParams: { tab: tab === 'list' ? null : tab }, queryParamsHandling: 'merge', replaceUrl: true });
  }

  /** Noms donnés aux lecteurs d'écran pour les boutons d'une ligne. */
  protected readonly more = (name: string) => t('Autres actions pour {{name}}', { name });

  protected actionsFor(device: Device): MenuAction[] {
    const name = device.name;
    return [
      { icon: 'bi-pencil', name: t('Modifier'), label: t('Modifier {{name}}', { name }), run: () => this.run(this.actions.edit(device)) },
      ...(this.park.positionOf(device) ? [{ icon: 'bi-map', name: t('Voir sur la carte'), label: t('Voir {{name}} sur la carte', { name }), link: '/map', params: { device: device.id } }] : []),
      // La liaison reste aux membres du compte, jamais à une assistance ; la corbeille se rattrape.
      // Ce qui est propre à un capteur du commerce ou à une machine est sur sa page.
      ...(!this.session.member() || device.bought || device.machine ? [] : device.linked ? [
        { icon: 'bi-key', name: t('Changer la clé'), label: t('Changer la clé de {{name}}', { name }), run: () => this.run(this.actions.renewKey(device)) },
        { icon: 'bi-plug', name: t('Délier la carte'), label: t('Délier la carte de {{name}}', { name }), run: () => this.run(this.actions.unlink(device)) },
      ] : [
        { icon: 'bi-link-45deg', name: t('Relier une carte'), label: t('Relier une carte à {{name}}', { name }), run: () => this.run(this.actions.renewKey(device)) },
      ]),
      { icon: 'bi-trash', name: t('Mettre à la corbeille'), label: t('Mettre {{name}} à la corbeille', { name }), danger: true, run: () => this.run(this.actions.remove(device)) },
    ];
  }

  protected readonly search = signal('');
  protected readonly state = linkedSignal<State>(() => states.find((s) => s === this.status()) ?? 'all');
  /** Changer un filtre ramène à la première page. */
  protected readonly page = linkedSignal({
    source: () => ({ place: this.place(), room: this.room(), search: this.search(), state: this.state() }),
    computation: () => 1,
  });

  private readonly resource = httpResource<DeviceList>(() => {
    const params: Record<string, string | number | boolean> = { page: this.page() };
    const [place, room, search, state] = [this.place(), this.room(), this.search(), this.state()];
    if (place) params['place'] = place;
    if (room) params['room'] = room;
    if (search) params['search'] = search;
    if (state !== 'all') params['online'] = state === 'online';
    return { url: '/api/devices', params };
  });
  protected readonly list = latest(this.resource);
  protected readonly failed = computed(() => this.park.failed() || !!this.resource.error());

  protected readonly states = computed(() => {
    const { online, offline } = this.list() ?? { online: 0, offline: 0 };
    return [
      { value: 'all' as State, name: t('Tous'), count: online + offline },
      { value: 'online' as State, name: t('En ligne'), count: online },
      { value: 'offline' as State, name: t('Hors ligne'), count: offline },
    ];
  });
  /** Le lieu choisi, ou celui de la pièce choisie : un lien peut ne donner qu'elle. */
  protected readonly placeId = computed(() => this.place() || this.rooms.find(this.room())?.placeId || '');
  protected readonly arranged = computed(() => !!this.rooms.all()?.length);
  /** Les pièces du lieu choisi, ou du seul qu'il y ait. Pour « Tous les lieux », aucune. */
  protected readonly roomChoices = computed(() => {
    const places = this.park.places() ?? [];
    return this.rooms.in(this.placeId() || (places.length === 1 ? places[0].id : null));
  });
  /** Les lignes telles que le serveur les a rangées, sous le nom de leur pièce dès qu'il y a des pièces. */
  protected readonly groups = computed(() => {
    const rows = this.rows();
    const groups: { key: string; name: string | null; icon: string; rows: typeof rows }[] = [];
    const arranged = this.arranged();
    const several = !this.placeId() && (this.park.places()?.length ?? 0) > 1;
    for (const row of rows) {
      const key = arranged ? `${row.device.placeId}/${row.room?.id ?? ''}` : '';
      if (groups.at(-1)?.key !== key) {
        const name = !arranged ? null : [row.room?.name ?? t('Sans affectation'), several ? row.place : ''].filter(Boolean).join(' · ');
        groups.push({ key, name, icon: row.room ? iconOfRoom(row.room) : 'bi-question-circle', rows: [] });
      }
      groups.at(-1)!.rows.push(row);
    }
    return groups;
  });
  protected readonly rows = computed(() =>
    (this.list()?.page.items ?? []).map((device) => {
      const roomOf = (id: string) => device.elementRooms.find((e) => e.element === id)?.roomId ?? null;
      const own = device.elements.find((e) => e.id === device.row);
      // Une ampoule ou une porte du commerce est un seul objet : son état se lit sur sa ligne, pas sous elle.
      const only = (device.bought || device.machine) && device.elements.length === 1 ? device.elements[0] : null;
      const objects = device.row || only ? [] : device.elements.filter((e) => roomOf(e.id) === device.roomId);
      return {
        device, bulb: own ? this.objectOf(device, own) : null,
        // Ceux qui sont au même endroit que leur carte se lisent sous elle.
        count: objects.length, objects: this.folded.has(device.id) ? [] : objects.map((e) => this.objectOf(device, e)),
        key: `${device.id}/${device.row ?? ''}`,
        room: this.rooms.find(device.row ? roomOf(device.row) : device.roomId),
        kind: device.kind,
        category: this.catalog.categoryName(device.kind.category),
        type: this.catalog.contractOf(device.id)?.name ?? null,
        state: stateOf(device),
        cause: device.online ? null : (this.list()?.causes[device.id] ?? null),
        place: this.park.placeName(device.placeId),
        measures: [
          ...(only && device.online ? [this.objectOf(device, only)].filter((one) => one.text)
            .map((one) => ({ metric: one.id, name: this.catalog.of(device.id).kind(only.kind)?.name ?? one.name, text: one.text })) : []),
          ...device.latest.map((l) => ({ metric: l.metric, name: this.catalog.of(device.id).name(l.metric), text: this.catalog.of(device.id).measure(l) })),
        ],
        seen: device.lastSeenAt ? t('Vu {{ago}}', { ago: ago(device.lastSeenAt, this.clock.now()) }) : t('Jamais vu'),
      };
    }),
  );

  constructor() {
    const live = inject(Live);
    refreshOnChange(() => { this.sensors.reload(); this.homes.reload(); });
    effect(() => {
      if (live.changes() > 0) untracked(() => this.resource.reload());
    });
    effect(() => {
      const devices = this.list()?.page.items;
      if (devices) untracked(() => this.catalog.follow(devices));
    });
  }

  protected reload(): void {
    this.resource.reload();
    this.park.reload();
  }

  /** Un objet derrière sa carte. Elle est hors ligne : lui aussi. */
  private objectOf(device: Device, element: DeviceElement) {
    const kind = this.catalog.of(device.id).kind(element.kind);
    const { name, text, lost } = kind ? bulbOf(kind, element) : { name: element.name || element.id, text: '', lost: element.reachable === false };
    return {
      id: element.id, name, icon: kind ? iconOf(kind, this.catalog.categories()) : 'bi-cpu',
      text: device.online ? text : stateOf(device), off: !device.online || lost,
    };
  }

  protected chooseRoom(room: string): void {
    void this.router.navigate([], { queryParams: { place: this.placeId() || null, room: room || null }, queryParamsHandling: 'merge', replaceUrl: true });
  }

  protected choosePlace(place: string): void {
    // Une pièce est dans un lieu : en changer la fait perdre.
    void this.router.navigate([], { queryParams: { place: place || null, room: null }, queryParamsHandling: 'merge', replaceUrl: true });
  }

  private readonly compatible = inject(CompatibleActions);

  /** Sans capteur du commerce ni boîtier, il n'y a qu'une chose à ajouter : une carte. */
  protected async add(): Promise<void> {
    const { choice, found, heard } = this.sensors.open() || this.boxes.all()?.length ? await this.sensorActions.choose() : { choice: 'card', found: null, heard: null };
    if (found && found.entry !== 'card' || heard) {
      const added = found ? await this.compatible.add(found) : await this.compatible.start(heard!);
      if (added === 'sensor') this.open('sensors');
      else if (added) this.reload();
    } else if (found || choice === 'card') await this.run(this.actions.edit(null));
    else if (choice === 'zigbee') await this.run(this.sensorActions.addHome());
    else if (choice === 'relay') await this.addRelay();
    else if (choice === 'machine') await this.router.navigate(['/machines/new']);
    else if (choice === 'sensor' && (await this.sensorActions.add())) this.open('sensors');
  }

  /** Le serveur est aussitôt un appareil ; ses capteurs, eux, attendent d'être qualifiés. */
  private async addRelay(): Promise<void> {
    const added = await this.sensorActions.addRelay();
    if (!added) return;
    this.reload();
    if (added.read) this.open('sensors');
    else await this.router.navigate(['/devices', added.access.id]);
  }

  protected readonly news = computed(() => this.homes.news().map(({ home, things }) => ({
    home, text: things.length === 1 ? t('1 nouvel appareil dans {{home}} : {{name}}.', { home: home.name, name: things[0].name })
      : t('{{count}} nouveaux appareils dans {{home}}.', { count: things.length, home: home.name }),
  })));

  /** Relit la liste si l'action a été faite. */
  protected async run(action: Promise<boolean>): Promise<void> {
    if (await action) this.reload();
  }
}
