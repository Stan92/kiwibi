import { NgTemplateOutlet } from '@angular/common';
import { HttpClient, HttpErrorResponse, httpResource } from '@angular/common/http';
import { Component, computed, effect, inject, input, linkedSignal, signal, untracked, viewChild } from '@angular/core';
import { Title } from '@angular/platform-browser';
import { Router, RouterLink } from '@angular/router';
import { TabsModule } from 'ngx-bootstrap/tabs';
import { firstValueFrom } from 'rxjs';
import { Catalog, Order, OrderGroup, Values, canPrepare, groupOrders, settingOf, summary, withChoices } from '../../core/catalog';
import { Favorites } from '../../core/favorites';
import { BatteryOutlook, outlookText } from '../../core/battery';
import { Point, UsualRange } from '../../core/chart';
import { Clock } from '../../core/clock';
import { errorMessage } from '../../core/errors';
import { DeviceElement, ElementKind, allName, countText, label, lightCodes, elementKey, orderCode, split } from '../../core/elements';
import { describeOrder, orderIcons, progress, statusNames } from '../../core/events';
import { batteryNotice } from '../../core/alerts';
import { ago, answers, dateOnly, dateTime, periodOf, stateOf } from '../../core/format';
import { latest } from '../../core/latest';
import { locale } from '../../core/locale';
import { Live } from '../../core/live';
import { LiveState } from '../../core/live-video';
import { Device, DeviceCommand, DeviceEvent, Page } from '../../core/models';
import { Park } from '../../core/park';
import { Rooms } from '../../core/rooms';
import { reloader } from '../../core/refresh';
import { Schedule, localZone } from '../../core/schedules';
import { Session } from '../../core/session';
import { DeviceSettings } from '../history/device-settings';
import { OfflineHelp } from './offline-help';
import { canTime, durationText, endOf, pendingEnds, timedStart } from '../../core/timed';
import { Target, targetsOf } from '../../core/targets';
import { Toasts } from '../../core/toasts';
import { Band } from '../../shared/band';
import { TabBar } from '../../shared/tab-bar';
import { Dialogs } from '../../shared/dialogs';
import { Homes } from '../../core/homes';
import { MachineView } from '../../core/machines';
import { Sensor, SensorValues, Sensors } from '../../core/sensors';
import { SensorActions } from '../sensors/sensor-actions';
import { DeviceRules } from '../alerts/device-rules';
import { RuleActions } from '../alerts/rule-actions';
import { EventList } from '../../shared/event-list';
import { LiveView } from './live-view';
import { PlaceMapDialog } from './place-map-dialog';
import { SurveillanceCard } from './surveillance-card';
import { MachineMoveDialog } from '../machines/machine-move';
import { MeasureChart } from '../../shared/measure-chart';
import { Gaps, gapsText, keptText } from '../../core/gaps';
import { ExportDialog } from './export-dialog';
import { KeptDialog } from './kept-dialog';
import { Face } from '../../shared/face';
import { MenuAction, MoreMenu } from '../../shared/more-menu';
import { Pager } from '../../shared/pager';
import { Stack } from '../../shared/stack';
import { CardSwapPanel } from './card-swap';
import { DeviceAbout } from './device-about';
import { DeviceActions } from './device-actions';
import { DeviceHealth } from './device-health';
import { Fleet, fleetStates } from '../../core/fleet';
import { Ideas } from '../ideas/ideas';
import { DeviceAutomations } from './device-automations';
import { HomeThings } from './home-things';
import { ElementAction, ElementList, ElementOutcome } from './element-list';
import { Swatch } from '../../shared/swatch';
import { FaultLog } from '../problems/fault-log';
import { HistoryChoice, HistoryFilter, everything } from './history-filter';
import { OrderControl } from './order-control';
import { PhotoList } from './photo-list';
import { TimedLine } from './timed-line';
import { TranslatePipe } from '@ngx-translate/core';
import { mark, t } from '../../core/translation';

const HOUR = 3_600_000;

/** « refresh » : l'attente entre deux lectures. Une courbe d'un mois ne change pas chaque seconde. */
const ranges = [
  { hours: 1, name: mark('1 heure'), refresh: 5_000 },
  { hours: 24, name: mark('24 heures'), refresh: 60_000 },
  { hours: 168, name: mark('7 jours'), refresh: 300_000 },
  { hours: 720, name: mark('30 jours'), refresh: 300_000 },
];

/** L'entretien de la carte : dans le menu de l'en-tête, avec sa liaison, et non parmi les commandes de tous les jours. */
const upkeepCodes = ['reboot', 'shutdown'];

/** Le groupe où se rangent les éléments d'une sorte : celui qu'elle annonce, à défaut son nom. */
const groupOf = (kind: ElementKind) => kind.group ?? kind.name;

const tabNames = {
  live: { name: mark('Direct'), icon: 'bi-camera-video' },
  things: { name: mark('Ses appareils'), icon: 'bi-diagram-3' },
  orders: { name: mark('Commandes'), icon: 'bi-sliders' },
  automations: { name: mark('Automatismes'), icon: 'bi-diagram-2' },
  measures: { name: mark('Mesures'), icon: 'bi-graph-up' },
  photos: { name: mark('Photos'), icon: 'bi-camera' },
  journal: { name: mark('Journal'), icon: 'bi-clock-history' },
  alerts: { name: mark('Alertes'), icon: 'bi-bell' },
  about: { name: mark('Description'), icon: 'bi-card-text' },
};
type TabCode = keyof typeof tabNames;

@Component({
  imports: [Band, CardSwapPanel, DeviceAbout, DeviceSettings, OfflineHelp, DeviceHealth, DeviceRules, DeviceAutomations, ElementList, EventList, FaultLog, HistoryFilter, HomeThings, LiveView, MeasureChart, MoreMenu, NgTemplateOutlet, OrderControl, Face, Pager, PhotoList, RouterLink, Stack, SurveillanceCard, Swatch, TabBar, TabsModule, TimedLine, TranslatePipe],
  templateUrl: './device.html',
  providers: [Ideas],
})
export class DevicePage {
  /** L'identifiant, dans l'adresse. */
  readonly id = input.required<string>();
  /** La rubrique ouverte, dans l'adresse : on y revient, et un lien peut y mener. */
  readonly tab = input<string>();
  /** La mesure et la durée de la courbe, si un lien les demande. */
  readonly askedMetric = input<string | undefined>(undefined, { alias: 'metric' });
  readonly askedHours = input<string | undefined>(undefined, { alias: 'hours' });

  protected readonly text = {
    fold: (name: string) => t('Replier {{name}}', { name }),
    unfold: (name: string) => t('@devices.unfold', { name }),
    more: (name: string) => t('Autres actions pour {{name}}', { name }),
  };
  protected readonly parent = computed(() => ({ name: t('Appareils'), link: '/devices' }));

  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly clock = inject(Clock);
  private readonly dialogs = inject(Dialogs);
  private readonly toasts = inject(Toasts);
  private readonly park = inject(Park);
  private readonly rooms = inject(Rooms);
  private readonly catalog = inject(Catalog);
  private readonly words = computed(() => this.catalog.of(this.id()));
  protected readonly actions = inject(DeviceActions);
  protected readonly session = inject(Session);

  private readonly resource = httpResource<Device>(() => `/api/devices/${encodeURIComponent(this.id())}`);
  protected readonly device = latest(this.resource, this.id);
  protected readonly missing = computed(() => {
    const error = this.resource.error();
    return error instanceof HttpErrorResponse && error.status === 404;
  });
  protected readonly problem = computed(() => {
    const error = this.resource.error();
    return error && !this.missing() ? errorMessage(error) : null;
  });

  protected readonly kind = computed(() => this.device()!.kind);
  protected readonly category = computed(() => this.catalog.categoryName(this.kind().category));
  protected readonly state = computed(() => stateOf(this.device()!));
  /** Ce que la carte a annoncé d'elle-même, si elle s'est décrite. */
  protected readonly contract = computed(() => this.catalog.contractOf(this.id()));
  /**
   * La phrase sur une mesure ou un ordre (« temperature », « alarm: ») : celle qu'un administrateur a écrite dans
   * Kiwibi, à défaut celle de la carte.
   */
  protected about(key: string): string | null {
    const base = key.split('.')[0];
    return this.device()!.abouts[base]?.text ?? this.contract()?.about[base] ?? null;
  }
  /** La rubrique « Description » : pour les administrateurs, si la carte s'est décrite. */
  private readonly describable = computed(() => {
    const contract = this.contract();
    return this.session.canManage() && !!contract && (contract.describable.length > 0 || contract.confidential.length > 0
      || this.device()!.closed.length > 0 || !!contract.kinds?.length);
  });
  /** Des textes de la carte que personne n'a encore acceptés pour l'assistant, ni remplacés. */
  protected readonly unread = computed(() => {
    const contract = this.contract();
    const { aboutAccepted, abouts } = this.device()!;
    return !!contract?.aboutPrint && aboutAccepted !== contract.aboutPrint && Object.keys(contract.about).some((key) => !abouts[key]);
  });

  /** Le modèle annoncé par la carte, si elle s'est décrite. */
  protected readonly type = computed(() => this.contract()?.name ?? null);
  protected readonly place = computed(() => this.rooms.where(this.device()!));
  protected readonly position = computed(() => this.park.positionOf(this.device()!));
  protected readonly seen = computed(() => {
    const at = this.device()!.lastSeenAt;
    return at ? t('Vu {{ago}}', { ago: ago(at, this.clock.now()) }) : t('Jamais vu');
  });

  // Mesures
  protected readonly ranges = ranges;
  protected readonly hours = linkedSignal(() => ranges.find((r) => String(r.hours) === this.askedHours())?.hours ?? 24);
  private readonly chosenMetric = linkedSignal<string | null>(() => this.askedMetric() ?? null);
  /** En tête de page : trois mesures, celles de sa pile après les autres. */
  protected readonly headTiles = computed(() => {
    const own = (tile: { metric: string }) => tile.metric.startsWith('battery');
    return [...this.tiles().filter((tile) => !own(tile)), ...this.tiles().filter(own)].slice(0, 3);
  });
  protected readonly tiles = computed(() =>
    (this.device()?.latest ?? []).map((l) => ({
      metric: l.metric, name: this.words().name(l.metric), text: this.words().measure(l), at: ago(l.at, this.clock.now()),
    })),
  );
  protected readonly metric = computed(() => {
    const names = this.device()?.latest.map((l) => l.metric) ?? [];
    return [this.chosenMetric(), 'temperature'].find((m) => m && names.includes(m)) ?? names[0] ?? null;
  });
  protected readonly metricLabel = computed(() => this.words().name(this.metric() ?? ''));
  private readonly measures = httpResource<Point[]>(() =>
    this.metric()
      ? { url: `/api/devices/${encodeURIComponent(this.id())}/measurements`, params: { metric: this.metric()!, hours: this.hours() } }
      : undefined,
  );
  // Une autre grandeur ou une autre durée : l'ancienne courbe ne doit pas rester sous un nouveau titre.
  private readonly points = latest(this.measures, () => `${this.id()}|${this.metric()}|${this.hours()}`);
  protected readonly series = computed(() => {
    const points = this.points();
    const now = Date.now();
    const to = Math.max(now, Date.parse(this.ahead().at(-1)?.at ?? '') || 0);
    return { points: points ?? [], loading: !points && !this.measures.error(), from: now - this.hours() * HOUR, to };
  });
  // Batterie
  private readonly outlookResource = httpResource<BatteryOutlook | null>(() =>
    this.metric() === 'battery' && this.device()?.online ? `/api/devices/${encodeURIComponent(this.id())}/battery` : undefined);
  private readonly outlook = latest(this.outlookResource, this.id);
  /** D'un capteur à pile, qui met des mois à se vider, on ne dit pas qu'il reste à apprendre. */
  protected readonly battery = computed(() => {
    const known = this.metric() === 'battery' && this.device()?.online ? this.outlook() : null;
    return !known || (known.outlook === 'learning' && this.device()!.bought) ? null : { ...outlookText(known, dateOnly), learning: known.outlook === 'learning' };
  });
  /** La suite prévue, si elle tient dans la durée montrée : sinon elle écraserait les mesures. */
  protected readonly ahead = computed(() => {
    const known = this.battery() ? this.outlook() : null;
    return known?.hours && known.hours <= this.hours() ? known.ahead : [];
  });

  protected async warnBattery(): Promise<void> {
    const { id, name, placeId } = this.device()!;
    await this.ruleActions.edit(null, { id, name }, {
      name: '', placeId, deviceId: id, kind: 'battery', signal: 'battery', comparison: null, threshold: null, minutes: batteryNotice,
    });
  }

  /** Sur 30 jours, elle ferait trente vagues illisibles. */
  private readonly usualRanges = httpResource<UsualRange[]>(() =>
    this.metric() && this.hours() <= 168 ? { url: `/api/devices/${encodeURIComponent(this.id())}/usual`, params: { metric: this.metric()! } } : undefined,
  );
  // Un repère en plus : sans lui, la courbe se lit quand même.
  protected readonly usual = computed(() => (this.usualRanges.hasValue() ? this.usualRanges.value() : []));
  protected readonly measuresFailed = computed(() => !!this.measures.error());
  private measuredAt = Date.now();

  // Ce qui manque : un repère de plus, sans lequel la courbe se lit quand même.
  private readonly gapsResource = httpResource<Gaps>(() =>
    this.metric() ? { url: `/api/devices/${encodeURIComponent(this.id())}/gaps`, params: { metric: this.metric()!, hours: this.hours() } } : undefined);
  protected readonly gaps = latest(this.gapsResource, () => `${this.id()}|${this.metric()}|${this.hours()}`);
  protected readonly gapsText = gapsText;
  protected readonly keptText = keptText;

  protected showKept(): void {
    void this.dialogs.open(KeptDialog, { device: this.id(), metric: this.metric()!, keeps: !this.device()!.bought, start: Math.max(24, this.hours()) });
  }

  protected async exportMeasures(): Promise<void> {
    const dialog = await this.dialogs.open(ExportDialog, {
      device: { id: this.id(), name: this.device()!.name }, measures: this.tiles().map((tile) => ({ code: tile.metric, name: tile.name })),
    });
    if (!dialog.done) return;
    this.toasts.success(dialog.tooBig ? t('Trop de lignes pour Excel : le fichier est en CSV, dans vos téléchargements.') : t('Le fichier est dans vos téléchargements.'));
  }

  protected show(metric: string): void {
    this.chosenMetric.set(metric);
  }

  // Direct
  /** Cette caméra sait donner le direct, et la personne est membre du compte. */
  private readonly filmed = computed(() => this.session.member() && !!this.device()?.capabilities.includes('live_start'));
  private readonly liveResource = httpResource<LiveState | null>(() => (this.filmed() ? `/api/devices/${encodeURIComponent(this.id())}/live` : undefined));
  protected readonly live = latest(this.liveResource, this.id);
  /** Sans attendre, la page s'ouvrirait sur une rubrique puis sauterait au direct. */
  protected readonly liveKnown = computed(() => !this.filmed() || !!this.live() || !this.liveResource.isLoading());
  protected readonly reloadLive = reloader(this.liveResource);
  /** « Prendre une photo », pour qui peut commander. */
  protected readonly photoOrder = computed(() =>
    (this.session.canManage() && this.device()!.capabilities.includes('take_photo') ? this.words().order('take_photo') : undefined) ?? null);

  // Rubriques
  protected readonly photoTotal = signal(0);
  protected readonly automationTotal = signal(0);
  /** Une rubrique n'existe que si elle a quelque chose à montrer. La première est celle qui s'ouvre. */
  protected readonly tabs = computed(() => {
    // Les ampoules d'une passerelle se commandent ici, même sans autre fonction.
    const orders = this.orderGroups().length > 0 || this.kinds().length > 0;
    const counts: Partial<Record<TabCode, number>> = { photos: this.photoTotal(), automations: this.automationTotal() };
    const shown: Record<TabCode, boolean> = {
      live: !!this.live(),
      things: this.isHome(),
      // Un capteur ne se commande pas, mais il peut déclencher : qui gère peut toujours en créer un.
      automations: this.automationTotal() > 0 || this.session.canManage(),
      // Une carte sans mesure a quand même son état (Wi-Fi, démarrages, coupures) dans cette rubrique.
      orders, measures: !!this.metric() || (!orders && !this.isHome() && !this.carries()) || this.healthKnown(), photos: this.photoTotal() > 0, journal: true, alerts: true, about: this.describable(),
    };
    return (Object.keys(tabNames) as TabCode[]).filter((code) => shown[code])
      .map((code) => ({ code, ...tabNames[code], name: t(tabNames[code].name), count: counts[code] ?? 0 }))
      // Un simple capteur ne se commande pas : cette rubrique montre seulement ce qu'il dit.
      .map((tab) => (tab.code === 'orders' && (this.device()!.bought || this.device()!.machine) && !answers(this.device()!) && !this.orderGroups().length ? { ...tab, name: t('États'), icon: 'bi-toggles' } : tab));
  });
  // Un direct éteint n'est pas ce qu'on vient voir, ni les automatismes : la page s'ouvre alors sur la rubrique suivante.
  protected readonly active = computed(() => (this.tabs().find((t) => t.code === this.tab())
    ?? this.tabs().find((t) => t.code !== 'automations' && (t.code !== 'live' || this.live()?.on)))!.code);

  protected aboutSaved(): void {
    this.reloadDevice();
  }

  protected open(tab: TabCode): void {
    void this.router.navigate([], { queryParams: { tab }, queryParamsHandling: 'merge', replaceUrl: true });
  }

  // Ordres
  /** Une carte par fonction. Sans le droit de commander, on voit seulement les valeurs. */
  private readonly allGroups = computed(() => {
    const { capabilities, state } = this.device()!;
    const orders = capabilities.flatMap((code) => this.words().order(code) ?? [])
      .filter((order) => !order.internal && !upkeepCodes.includes(order.code));
    return groupOrders(orders.filter((order) => this.session.canManage() || settingOf(order, state)));
  });
  /** Les groupes des objets derrière la carte : « Ampoules ». */
  private readonly kindGroups = computed(() => new Set(this.kinds().map(groupOf)));
  protected readonly orderGroups = computed(() => {
    const { state } = this.device()!;
    const lamps = this.kindGroups();
    // Les objets ont chacun leur carte, au-dessus ; les ordres sans paramètre de leur groupe (« Ajouter une ampoule »)
    // sont à côté de leur titre. Ce qui reste du groupe vient en premier.
    const groups = this.allGroups()
      .map((g) => (lamps.has(g.name) ? { ...g, orders: g.orders.filter((o) => o.parameters.length) } : g))
      .filter((g) => g.orders.length);
    const first = [...groups.filter((g) => lamps.has(g.name)), ...groups.filter((g) => !lamps.has(g.name))];
    // Rien que des formulaires à remplir puis envoyer : un onglet chacun, ou aucun titre de plus s'il est seul.
    return first.map((group) => ({
      ...group, forms: group.orders.every((o) => o.parameters.length && !settingOf(o, state)),
    }));
  });
  /** Les ordres sans paramètre du groupe d'une sorte d'objet, et la phrase de la carte qui les décrit. */
  protected actionsOf(kind: ElementKind): ElementAction[] {
    const orders = this.allGroups().find((g) => g.name === groupOf(kind))?.orders ?? [];
    return orders.filter((o) => !o.parameters.length).map((order) => ({ order, about: this.about(order.code + ':') }));
  }

  // Éléments : les ampoules d'une passerelle.
  protected readonly kinds = computed(() => this.contract()?.kinds ?? []);
  protected readonly elements = computed(() => this.device()?.elements ?? []);
  protected kindsOf(group: OrderGroup): ElementKind[] {
    return this.kinds().filter((kind) => groupOf(kind) === group.name);
  }
  protected elementsOf(kind: ElementKind) {
    return this.elements().filter((element) => element.kind === kind.kind);
  }
  /** L'élément visé par le dernier ordre donné. */
  private readonly lastElement = signal<string | null>(null);
  /** La fin du dernier ordre donné à un élément : l'écran garde ou retire ce qu'il montrait d'avance. */
  protected readonly elementOutcomes = computed((): readonly ElementOutcome[] => {
    const order = this.current();
    const element = this.lastElement();
    if (!order || !element || !split(order.type) || !this.finished(order)) return this.batchOutcomes();
    return [{ id: order.id, element, ok: order.status === 'done' }];
  });
  /** « Tout éteindre » : un ordre par ampoule, et la fin de chacun à mesure qu'elle arrive. */
  private readonly batch = signal<{ kind: ElementKind | undefined; value: string; sent: { id: string; element: string; at: string }[] } | null>(null);
  private readonly batchOutcomes = signal<ElementOutcome[]>([]);
  private readonly targets = computed(() => ({ elements: this.elements(), kinds: this.kinds() }));
  /** Redémarrer, éteindre : seulement ce que la carte annonce savoir faire. */
  protected readonly upkeep = computed(() =>
    // Éteindre oblige à rebrancher la carte : jamais pendant une assistance, le serveur le refuse aussi.
    upkeepCodes.filter((code) => this.device()!.capabilities.includes(code) && (code !== 'shutdown' || this.session.member())).flatMap((code) => this.words().order(code) ?? []),
  );
  protected readonly upkeepBusy = computed(() => {
    const order = this.current();
    return upkeepCodes.includes(this.lastCode() ?? '') && (this.sending() || (!!order && !this.finished(order)));
  });
  protected readonly ideas = inject(Ideas);
  private readonly automations = viewChild(DeviceAutomations);
  private readonly own = computed(() => targetsOf(this.device()!, this.words()).find((one) => one.element === null));
  /** La cible d'un réglage de l'appareil lui-même, s'il peut se programmer. */
  private targetOf(code: string): Target | null {
    const orders = this.own()?.orders.filter((order) => order.code === code) ?? [];
    return orders.length ? { ...this.own()!, orders } : null;
  }

  /** Son lieu, touché : où il est, sur une petite carte. */
  protected async showPlace(d: Device): Promise<void> {
    const window = await this.dialogs.open(PlaceMapDialog, { device: d, place: this.place(), position: this.position(), canMove: this.session.canManage() });
    if (window.moving) this.edit();
  }

  /** Les gestes rares sur l'appareil : ses réglages, l'entretien de la carte, sa liaison, sa suppression. */
  protected menu(d: Device): MenuAction[] {
    const map = this.position() ? [{ icon: 'bi-map', name: t('Voir sur la carte'), link: '/map', params: { device: d.id } }] : [];
    if (!this.session.canManage()) return map;
    if (d.bought) return [
      { icon: 'bi-pencil', name: t('Modifier'), run: () => this.edit() },
      ...map,
      ...(this.session.member() ? this.sensorMenu(d) : []),
      { icon: 'bi-trash', name: t('Mettre à la corbeille'), danger: true, run: () => this.remove() },
    ];
    return [
      { icon: 'bi-pencil', name: t('Modifier'), run: () => this.edit() },
      ...map,
      // Seulement pour une carte reliée et en ligne : hors ligne, elle ne recevrait rien.
      ...this.upkeep().map((order) => ({
        icon: orderIcons[order.code], name: order.name, disabled: !d.online || this.sending(), run: () => this.maintain(order),
      })),
      // La liaison reste aux membres du compte, jamais à une assistance ; la corbeille se rattrape.
      ...(!this.session.member() ? [] : d.machine ? [
        { icon: 'bi-tags', name: t('Ses valeurs'), run: () => this.router.navigate(['/machines', d.id]) },
        { icon: 'bi-sliders', name: t('La commander'), run: () => this.router.navigate(['/machines', d.id, 'controls']) },
        { icon: 'bi-hdd-network', name: t('Changer de boîtier'), run: () => this.moveMachine() },
      ] : d.linked ? [
        { icon: 'bi-key', name: t('Changer la clé'), run: () => this.run(this.actions.renewKey(d)) },
        { icon: 'bi-arrow-repeat', name: t('Remplacer la carte'), run: () => this.run(this.actions.replaceCard(d)) },
        { icon: 'bi-plug', name: t('Délier la carte'), run: () => this.run(this.actions.unlink(d)) },
      ] : [{ icon: 'bi-link-45deg', name: t('Relier une carte'), run: () => this.run(this.actions.renewKey(d)) }]),
      { icon: 'bi-trash', name: t('Mettre à la corbeille'), danger: true, run: () => this.remove() },
    ];
  }

  // Un capteur du commerce : son accès, et ce que veulent dire ses messages. Jamais pendant une assistance.
  private readonly ruleActions = inject(RuleActions);
  private readonly sensorActions = inject(SensorActions);
  private readonly sensors = inject(Sensors);
  private readonly homes = inject(Homes);
  /** Son Zigbee2MQTT, s'il en vient ou s'il en est un. Pour qui gère seulement. */
  protected readonly zigbee = computed(() => this.homes.of(this.id()));
  /** C'est Zigbee2MQTT lui-même : ses appareils ont chacun leur page. */
  protected readonly isHome = computed(() => !!this.zigbee() && !this.zigbee()!.thing);
  /** Un Zigbee2MQTT ou un serveur LoRaWAN : il porte d'autres appareils, et ne mesure rien lui-même. */
  private readonly carries = computed(() => !!this.device()?.bought && this.device()!.kind.category === 'gateway');
  /** Un capteur du commerce, relayé ou non, ou un serveur LoRaWAN. « homes » d'abord : un appareil Zigbee n'en a pas. */
  private readonly sensorResource = httpResource<Sensor>(() =>
    this.device()?.bought && this.homes.all() && !this.zigbee() && this.session.canManage() && this.session.member() ? `/api/sensors/${encodeURIComponent(this.id())}` : undefined);
  protected readonly sensor = latest(this.sensorResource, this.id);
  protected readonly suspended = computed(() => !!(this.isHome() ? this.zigbee()!.home : this.sensor())?.suspended);
  private readonly valuesResource = httpResource<SensorValues>(() => (this.sensor() && !this.sensor()!.relay ? `/api/sensors/${encodeURIComponent(this.id())}/values` : undefined));
  /** Ce que le capteur s'est mis à envoyer et que Kiwibi croit reconnaître. Le reste ne vaut pas de déranger quelqu'un. */
  protected readonly freshValues = computed(() =>
    (this.valuesResource.hasValue() ? this.valuesResource.value().values : []).filter((v) => v.new && v.rule.use !== 'ignore').map((v) => v.rule.path || v.rule.topic));
  /** Il parle, mais cette mesure n'arrive plus depuis longtemps : son programme a pu changer. */
  protected readonly lostValues = computed(() => {
    const d = this.device();
    if (!d?.bought || !d.online || !d.lastSeenAt) return [];
    return d.latest.filter((l) => Date.parse(d.lastSeenAt!) - Date.parse(l.at) > 72 * HOUR).map((l) => this.words().name(l.metric));
  });

  /** Pourquoi il ne dit plus rien. D'abord la maison : si elle est coupée, l'appareil n'y est pour rien. */
  protected readonly offlineHint = computed(() => {
    const from = this.zigbee();
    const sensor = this.sensor();
    if (sensor?.relay) return t("Il n'envoie plus rien, donc ses capteurs non plus. Vérifiez que ce serveur est en marche, et que son envoi vers Kiwibi est toujours réglé.");
    if (sensor?.source) return t("Il n'envoie plus rien depuis plus longtemps que d'habitude. Vérifiez sa pile, puis la réception LoRaWAN à cet endroit. C'est « {{server}} » qui envoie pour lui.", { server: sensor.source });
    if (!from) return t("Il n'envoie plus rien depuis plus longtemps que d'habitude. Vérifiez sa pile ou sa prise, puis le Wi-Fi à cet endroit.");
    if (!from.home.online) return t("{{home}} ne répond plus : ses appareils ne peuvent rien recevoir. Vérifiez que l'ordinateur où il tourne est allumé et relié à Internet.", { home: from.home.name });
    return t('Zigbee2MQTT ne le joint plus. Vérifiez sa pile ou sa prise.');
  });

  // Une machine Modbus : son boîtier, et pourquoi elle se tait.
  private readonly machineResource = httpResource<MachineView>(() =>
    this.device()?.machine && !this.device()!.online && this.session.canManage() && this.session.member() ? `/api/machines/${encodeURIComponent(this.id())}` : undefined);
  private readonly machine = latest(this.machineResource, this.id);
  /** Le boîtier d'abord : sans lui, la machine n'y est pour rien. */
  protected readonly machineHint = computed(() => {
    const box = this.machine();
    if (box && !box.boxName) return t("Son boîtier n'est plus dans Kiwibi. Branchez-la à un autre, puis ouvrez « Autres actions » et « Changer de boîtier ».");
    if (box && !box.boxOnline) return t("« {{name}} », qui la lit, est hors ligne. Vérifiez qu'il est allumé et relié à Internet.", { name: box.boxName! });
    return t("Elle ne répond plus au boîtier qui la lit. Vérifiez qu'elle est allumée, puis les fils qui vont jusqu'à lui.");
  });

  private async moveMachine(): Promise<void> {
    if (!(await this.dialogs.open(MachineMoveDialog, { machine: this.device()! })).done) return;
    this.toasts.success(t('Enregistré.'));
    this.machineResource.reload();
    this.reload();
  }

  private sensorMenu(d: Device): MenuAction[] {
    const access = {
      icon: this.suspended() ? 'bi-play-circle' : 'bi-pause-circle', name: this.suspended() ? t("Rétablir l'accès") : t("Suspendre l'accès"),
      run: () => this.suspend(),
    };
    if (this.isHome()) return [{ icon: 'bi-key', name: t('Changer le mot de passe'), run: () => this.sensorActions.renew(d, true) }, access];
    // Un appareil Zigbee n'a pas d'accès à lui : tout passe par son Zigbee2MQTT. Pas encore lu : rien à proposer.
    const sensor = this.sensor();
    if (!sensor) return [];
    if (sensor.relay) return [
      { icon: 'bi-collection', name: t('Nouveaux capteurs'), run: () => this.sensorActions.newcomers(d) },
      { icon: 'bi-key', name: t('Changer le mot de passe'), run: () => this.sensorActions.renewRelay(d) },
      access,
    ];
    return [
      { icon: 'bi-tags', name: t('Ce que veulent dire ses valeurs'), run: () => this.requalify() },
      ...(sensor.commanded === null ? [] : [this.commandable()
        ? { icon: 'bi-toggle-on', name: t('Permettre de commander'), run: () => this.command() }
        : { icon: 'bi-toggle-off', name: t('Ne plus commander'), run: () => this.command() }]),
      { icon: 'bi-envelope', name: t('Voir ses messages'), run: () => this.sensorActions.read(d) },
      { icon: 'bi-hourglass-split', name: t('Silence avant alerte'), run: () => this.run(this.sensorActions.silence(d)) },
      // Relayé, il n'a pas de mot de passe à lui.
      ...(sensor.source ? [] : [{ icon: 'bi-key', name: t('Changer le mot de passe'), run: () => this.sensorActions.renew(d) }]),
      ...(sensor.source || !this.sensors.web() ? [] : [{ icon: 'bi-link-45deg', name: t('Adresse avec clé'), run: () => this.key(sensor) }]),
      access,
    ];
  }

  private async key(sensor: Sensor): Promise<void> {
    await this.sensorActions.key(sensor);
    this.sensorResource.reload();
  }

  protected async requalify(): Promise<void> {
    if (!(await this.sensorActions.qualify(this.device()!))) return;
    this.toasts.success(t('Enregistré.'));
    this.valuesResource.reload();
    this.reload();
    // Ses courbes ont pu être refaites.
    this.measures.reload();
  }

  /** Une prise que Kiwibi sait commander, et que personne n'a encore permis de commander. */
  protected readonly commandable = computed(() => this.sensor()?.commanded === false);

  protected async command(): Promise<void> {
    if (!(await this.sensorActions.command(this.sensor()!))) return;
    this.sensorResource.reload();
    this.reload();
  }

  protected async suspend(): Promise<void> {
    await this.sensorActions.suspend(this.isHome() ? this.zigbee()!.home : this.sensor()!);
    this.sensorResource.reload();
  }

  /** Les gestes d'un réglage : le donner pour une durée, le programmer, le garder en favori. */
  protected gestures(d: Device, order: Order, timed: TimedLine): MenuAction[] {
    const name = order.name;
    const manager = this.session.canManage();
    const target = manager ? this.targetOf(order.code) : null;
    const lasting = manager && canTime(order) && !!timedStart(order, this.settingsOf(order, d.state)[order.code] ?? null) && !this.endsOf(order.code).length;
    const pinned = this.favorites.has(d.id, order.code);
    return [
      ...(lasting ? [{ icon: 'bi-hourglass-split', name: t('Pour une durée…'), disabled: !d.online || this.sending(), run: () => timed.open() }] : []),
      ...(target ? [{ icon: 'bi-clock', name: t('Programmer…'), run: () => this.plan(target) }] : []),
      ...(canPrepare(order) && this.session.member() ? [{
        icon: pinned ? 'bi-star-fill' : 'bi-star', name: pinned ? t('Retirer des favoris') : t('Ajouter aux favoris'),
        run: () => this.favorites.toggle(d.id, order.code, null, name),
      }] : []),
    ];
  }


  /** Programmer un réglage depuis « Commandes » : le message mène à la rubrique où il se retrouve. */
  private async plan(target: Target): Promise<void> {
    if (await this.automations()?.planner().edit(null, [target]))
      this.toasts.offer(t('Commande programmée.'), { label: t('Voir'), run: () => this.open('automations') });
  }

  /** Les réglages en vigueur d'une fonction, en quelques mots : « Activé · 12 ». Lus sur téléphone, carte repliée. */
  protected settings(group: OrderGroup): string {
    const state = this.device()!.state;
    const counts = this.kindsOf(group).map((kind) => countText(kind, this.elementsOf(kind))).filter(Boolean);
    return [...counts, ...group.orders.flatMap((order) => {
      const values = settingOf(order, state);
      return values ? summary(withChoices(order, state), values) || [] : [];
    })].slice(0, 2).join(' · ');
  }
  /** Les fonctions repliées. Elles ne le sont que sur un écran étroit : la feuille de styles en décide. */
  private readonly folded = linkedSignal<string, ReadonlySet<string> | null>({ source: this.id, computation: () => null });
  protected unfolded(group: OrderGroup): boolean {
    // Au départ, seule la première est ouverte.
    return this.folded() ? !this.folded()!.has(group.name) : group === this.orderGroups()[0];
  }
  protected fold(group: OrderGroup): void {
    const next = new Set(this.folded() ?? this.orderGroups().slice(1).map((g) => g.name));
    if (!next.delete(group.name)) next.add(group.name);
    this.folded.set(next);
  }

  /** Le dernier ordre donné : ce qu'il devient est écrit dans la carte de sa fonction. */
  private readonly lastCode = signal<string | null>(null);
  protected concerns(group: OrderGroup): boolean {
    return group.orders.some((o) => o.code === this.lastCode());
  }
  protected readonly sending = signal(false);
  private readonly sent = signal<DeviceCommand | null>(null);
  /** L'ordre qui vient d'être donné, tel que le serveur le connaît maintenant. */
  protected readonly current = computed(() => {
    const sent = this.sent();
    return sent && (this.commands()?.items.find((c) => c.id === sent.id) ?? sent);
  });
  /** Pour le seul formulaire de cet ordre : les autres gardent ce qu'on y écrit. */
  protected rejected(code: string): string | null {
    const order = this.current();
    return order?.type === code && this.unsuccessful(order) ? order.id : null;
  }
  protected unsuccessful(order: DeviceCommand): boolean {
    return order.status === 'failed' || order.status === 'expired';
  }
  protected finished(order: DeviceCommand): boolean {
    return order.status === 'done' || this.unsuccessful(order);
  }
  /** Le dernier ordre dont la fin a été annoncée : une seule annonce par ordre. */
  private announced: string | null = null;
  protected readonly progress = progress;
  protected readonly describeOrder = (command: DeviceCommand) => describeOrder(command, this.words(), this.targets());
  protected readonly statusNames = statusNames;
  protected readonly dateTime = dateTime;

  // Historique
  protected readonly eventChoice = linkedSignal<string, HistoryChoice>({ source: this.id, computation: () => everything });
  protected readonly commandChoice = linkedSignal<string, HistoryChoice>({ source: this.id, computation: () => everything });
  /** Changer d'appareil ou de filtre ramène à la première page. */
  protected readonly eventPage = linkedSignal({ source: this.eventChoice, computation: () => 1 });
  protected readonly commandPage = linkedSignal({ source: this.commandChoice, computation: () => 1 });
  private readonly signalList = httpResource<string[]>(() => `/api/devices/${encodeURIComponent(this.id())}/event-signals`);
  private readonly signals = latest(this.signalList, this.id);
  /** Ce qui peut se trouver dans l'historique de cet appareil : seulement les événements qu'il a déjà annoncés. */
  protected readonly eventKinds = computed(() => [
    { code: 'connection', name: t('En ligne, hors ligne') },
    { code: 'commands', name: t('Fin des commandes') },
    ...(this.signals() ?? []).map((code) => ({ code, name: this.words().name(code) })).sort((a, b) => a.name.localeCompare(b.name, locale())),
  ]);
  /** Les commandes que cet appareil sait exécuter, d'après ce qu'il annonce lui-même. */
  protected readonly commandKinds = computed(() =>
    [...(this.device()?.capabilities ?? []), ...this.kinds().flatMap((k) => k.orders.map((o) => orderCode(k.kind, o.code)))]
      .flatMap((code) => this.words().order(code) ?? []).map(({ code, name }) => ({ code, name })),
  );
  protected readonly filtered = (choice: HistoryChoice) => Object.values(choice).some(Boolean);
  private readonly eventList = httpResource<Page<DeviceEvent>>(() => {
    const { kind, from, to } = this.eventChoice();
    return { url: '/api/events', params: { device: this.id(), page: this.eventPage(), ...(kind && { kind }), ...periodOf(from, to) } };
  });
  private readonly commandList = httpResource<Page<DeviceCommand>>(() => {
    const { kind, from, to } = this.commandChoice();
    return {
      url: `/api/devices/${encodeURIComponent(this.id())}/commands`,
      params: { page: this.commandPage(), ...(kind && { type: kind }), ...periodOf(from, to) },
    };
  });
  protected readonly events = latest(this.eventList, this.id);
  protected readonly commands = latest(this.commandList, this.id);
  /** Ce qui est donné pour une durée : la fin prévue de chaque réglage. */
  private readonly scheduleList = httpResource<Schedule[]>(() => `/api/devices/${encodeURIComponent(this.id())}/schedules`);
  private readonly schedules = latest(this.scheduleList, this.id);
  protected readonly ends = computed(() => pendingEnds(this.schedules() ?? []));
  protected readonly canTime = canTime;
  protected readonly canPrepare = canPrepare;
  protected readonly favorites = inject(Favorites);
  protected readonly durationText = durationText;

  /** La fin prévue de ce réglage, en liste : vide s'il n'est pas donné pour une durée. */
  protected endsOf(code: string): Schedule[] {
    const end = endOf(this.ends(), code);
    return end ? [end] : [];
  }

  protected settingsOf(order: Order, state: Values): Record<string, Values | null> {
    return { [order.code]: settingOf(order, state) };
  }

  constructor() {
    const title = inject(Title);
    effect(() => title.setTitle(`${this.device()?.name ?? t('Appareil')} - Kiwibi`));
    effect(() => {
      this.id();
      untracked(() => {
        this.sent.set(null);
        this.batch.set(null);
      });
    });
    effect(() => this.followBatch());
    // La fin d'un ordre s'annonce par un message bref, où que l'on soit dans la page.
    effect(() => {
      const order = this.current();
      if (!order || !this.finished(order) || this.announced === order.id) return;
      this.announced = order.id;
      const given = untracked(() => this.describeOrder(order));
      // Ce qui a été demandé, comme dans le journal : « Radio : Activé ». La coche du message dit que c'est fait.
      const detail = given.detail.slice(0, 80);
      if (this.unsuccessful(order)) this.toasts.failure(t('{{name}} : {{detail}}', { name: given.name, detail: progress(order) }));
      else this.toasts.success(detail ? t('{{name}} : {{detail}}', { name: given.name, detail }) : given.name);
    });
    const live = inject(Live);
    effect(() => {
      if (live.changes() > 0) untracked(() => {
        this.reload();
        if (this.device()?.bought) this.homes.reload();
      });
    });
    // Une carte mise à jour a pu changer ce qu'elle annonce.
    effect(() => {
      const device = this.device();
      if (device) untracked(() => this.catalog.follow([device]));
    });
  }

  /** Ce qu'un ordre fait changer : relu même si une lecture était déjà en route. */
  private readonly reloadDevice = reloader(this.resource);
  /** Son état sur 7 jours : relu avec l'appareil. */
  private readonly fleetResource = httpResource<Fleet>(() => ({ url: '/api/fleet', params: { device: this.id() } }));
  protected readonly fleet = latest(this.fleetResource);
  /** L'état de cette carte est connu : elle est reliée et déjà vue. */
  protected readonly healthKnown = computed(() => !!this.fleet()?.devices.length);
  private readonly reloadFleet = reloader(this.fleetResource);
  protected readonly health = computed(() => {
    const state = this.fleet()?.devices[0]?.state;
    return state && state !== 'good' ? { state, name: t(fleetStates[state]) } : null;
  });
  private readonly reloadEvents = reloader(this.eventList);
  private readonly reloadCommands = reloader(this.commandList);
  protected readonly reloadEnds = reloader(this.scheduleList);

  protected reload(): void {
    this.reloadDevice();
    if (this.filmed()) this.reloadLive();
    this.reloadFleet();
    this.reloadEvents();
    this.signalList.reload();
    this.reloadCommands();
    this.reloadEnds();
    const wait = ranges.find((r) => r.hours === this.hours())!.refresh;
    if (this.measuresFailed() || Date.now() - this.measuredAt >= wait) {
      this.measuredAt = Date.now();
      this.measures.reload();
      this.gapsResource.reload();
      if (this.metric() === 'battery') this.outlookResource.reload();
    }
  }

  protected readonly send = async (order: Order, data: Values): Promise<boolean> => {
    const go = () => this.order(order.code, data);
    this.lastCode.set(order.code);
    this.lastElement.set(data[elementKey] ?? null);
    this.sent.set(null);
    if (order.warning) return this.dialogs.confirm(order.name, t('« {{name}} » : {{warning}}', { name: this.device()!.name, warning: order.warning }), order.name, go);
    if (this.sending()) return false;
    this.sending.set(true);
    try {
      await go();
      return true;
    } catch (error) {
      this.toasts.failure(t('{{name}} : {{detail}}', { name: order.name, detail: errorMessage(error) }));
      return false;
    } finally {
      this.sending.set(false);
    }
  };

  protected readonly sendAll = async (order: Order, value: string, elements: DeviceElement[]): Promise<string[]> => {
    if (this.sending()) return elements.map((e) => e.id);
    this.sending.set(true);
    this.sent.set(null);
    this.lastCode.set(order.code);
    this.commandChoice.set(everything);
    this.commandPage.set(1);
    this.batchOutcomes.set([]);
    this.batch.set(null);
    const sent: { id: string; element: string; at: string }[] = [];
    try {
      for (const { id } of elements) {
        const command = await this.post(order.code, { value, [elementKey]: id });
        sent.push({ id: command.id, element: id, at: command.createdAt });
      }
    } catch (error) {
      this.toasts.failure(t('{{name}} : {{detail}}', { name: order.name, detail: errorMessage(error) }));
    } finally {
      this.sending.set(false);
    }
    if (sent.length) this.batch.set({ kind: this.words().kind(elements[0].kind), value, sent });
    this.reloadCommands();
    this.reloadEnds();
    return elements.map((e) => e.id).filter((id) => !sent.some((one) => one.element === id));
  };

  /** Note la fin de chaque ordre d'un envoi groupé, puis l'annonce en une seule fois. */
  private followBatch(): void {
    const [batch, items, elements] = [this.batch(), this.commands()?.items ?? [], this.elements()];
    if (!batch) return;
    untracked(() => {
      const known = this.batchOutcomes();
      const fresh = batch.sent.filter(({ id }) => !known.some((one) => one.id === id)).flatMap(({ id, element, at }): ElementOutcome[] => {
        const command = items.find((one) => one.id === id);
        if (command) return this.finished(command) ? [{ id, element, ok: command.status === 'done' }] : [];
        // Absent d'une liste pas encore relue : rien n'est su. L'état de l'ampoule date peut-être d'avant l'ordre.
        if (!items.length || items.some((one) => Date.parse(one.createdAt) <= Date.parse(at))) return [];
        // Plus d'ordres que de lignes dans la liste : l'état annoncé par la carte fait foi.
        return elements.find((one) => one.id === element)?.state?.[lightCodes.on] === batch.value ? [{ id, element, ok: true }] : [];
      });
      if (!fresh.length) return;
      const all = [...known, ...fresh];
      this.batchOutcomes.set(all);
      if (all.length < batch.sent.length) return;
      this.batch.set(null);
      const lost = all.filter((one) => !one.ok).flatMap((one) => elements.find((e) => e.id === one.element) ?? []).map((e) => label(e, batch.kind?.name ?? ''));
      const [name, action] = [allName(batch.kind), batch.value === 'on' ? t('Allumer') : t('Éteindre')];
      if (lost.length) this.toasts.failure(t('{{action}} : sans succès pour {{names}}', { action, names: new Intl.ListFormat(locale()).format(lost) }));
      else this.toasts.success(t('{{name}} : {{detail}}', { name, detail: action }));
    });
  }

  /** Redémarrer ou éteindre : toujours confirmé, car le bouton n'est plus sous les yeux avec son contexte. */
  protected async maintain(order: Order): Promise<void> {
    this.lastCode.set(order.code);
    this.sent.set(null);
    const warning = order.warning ?? t('la carte ne répondra plus pendant un instant.');
    await this.dialogs.confirm(
      order.name, t('« {{name}} » : {{warning}}', { name: this.device()!.name, warning }), order.name,
      () => this.order(order.code, {}),
    );
  }

  /** Un réglage pour une durée, depuis sa fenêtre : une erreur y reste affichée. */
  protected readonly sendFor = async (order: Order, data: Values, minutes: number): Promise<void> => {
    this.lastCode.set(order.code);
    this.lastElement.set(data[elementKey] ?? null);
    this.sent.set(null);
    await this.order(order.code, data, minutes);
  };

  private post(type: string, data: Values, minutes: number | null = null): Promise<DeviceCommand> {
    const timed = minutes ? { minutes, timeZone: localZone() } : {};
    return firstValueFrom(this.http.post<DeviceCommand>(`/api/devices/${encodeURIComponent(this.id())}/commands`, { type, data, ...timed }));
  }

  private async order(type: string, data: Values, minutes: number | null = null): Promise<void> {
    // L'ordre donné doit être dans la liste : son résultat y est suivi. Les filtres sont retirés avant l'envoi,
    // pas après : la réponse peut tarder, et elle déferait un filtre choisi entre-temps.
    this.commandChoice.set(everything);
    this.commandPage.set(1);
    this.sent.set(await this.post(type, data, minutes));
    this.reloadCommands();
    // Une nouvelle commande sur ce réglage remplace la fin prévue ; une durée en ajoute une.
    this.reloadEnds();
  }

  protected async edit(): Promise<void> {
    await this.run(this.actions.edit(this.device()!));
  }

  /** Relit l'appareil si le geste a été fait. */
  protected async run(action: Promise<boolean>): Promise<void> {
    if (await action) this.resource.reload();
  }

  protected async remove(): Promise<void> {
    if (await this.actions.remove(this.device()!)) await this.router.navigateByUrl('/devices');
  }
}
