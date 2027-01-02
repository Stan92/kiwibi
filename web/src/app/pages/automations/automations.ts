import { httpResource } from '@angular/common/http';
import { Component, computed, inject, input, viewChild } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { Catalog } from '../../core/catalog';
import { freshIn } from '../../core/fresh';
import { dateTime } from '../../core/format';
import { latest } from '../../core/latest';
import { localPages } from '../../core/local-pages';
import { Park } from '../../core/park';
import { refreshOnChange, reloader } from '../../core/refresh';
import { Rooms } from '../../core/rooms';
import { Automations, Names, namesOf, sceneOrder, stepText, targetText } from '../../core/scenarios';
import { Modes } from '../../core/modes';
import { Scenes } from '../../core/scenes';
import { Schedule, resultText, timetableText } from '../../core/schedules';
import { Session } from '../../core/session';
import { mark, t } from '../../core/translation';
import { Band } from '../../shared/band';
import { EmptyState } from '../../shared/empty-state';
import { MoreMenu } from '../../shared/more-menu';
import { Pager } from '../../shared/pager';
import { PauseBand } from '../../shared/pause-band';
import { Dialogs } from '../../shared/dialogs';
import { ScheduleActions } from '../../shared/schedule-actions';
import { Tab, TabBar } from '../../shared/tab-bar';
import { ScheduleDialog } from '../devices/schedule-dialog';
import { Ideas } from '../ideas/ideas';
import { SceneList } from '../scenes/scene-list';
import { PauseDialog } from './pause-dialog';
import { ScheduleCalendarView } from './schedule-calendar';
import { ScenarioList } from './scenario-list';
import { WaitingList } from './waiting-list';

/** Tout ce que Kiwibi fait de lui-même : les scénarios, et les commandes programmées. */
@Component({
  imports: [Band, EmptyState, MoreMenu, Pager, PauseBand, RouterLink, ScenarioList, SceneList, ScheduleCalendarView, TabBar, TranslatePipe, WaitingList],
  templateUrl: './automations.html',
  providers: [Ideas],
})
export class AutomationsPage {
  /** La rubrique ouverte (« ?tab=calendar ») ; « ?device= » : le calendrier d'un seul appareil. */
  readonly tab = input<string>();
  readonly device = input<string>();
  protected readonly tabs: readonly Tab[] = [
    { code: 'scenarios', name: t('Scénarios'), icon: 'bi-diagram-2' },
    { code: 'schedules', name: t('Commandes programmées'), icon: 'bi-clock' },
    { code: 'calendar', name: t('Calendrier'), icon: 'bi-calendar3' },
    { code: 'scenes', name: t('Ambiances'), icon: 'bi-stars' },
  ];
  protected readonly active = computed(() => this.tabs.find((tab) => tab.code === this.tab())?.code ?? this.tabs[0].code);
  private readonly router = inject(Router);

  protected open(tab: string): void {
    void this.router.navigate([], { queryParams: { tab, device: null }, queryParamsHandling: 'merge', replaceUrl: true });
  }

  private readonly dialogs = inject(Dialogs);
  private readonly catalog = inject(Catalog);
  private readonly park = inject(Park);
  private readonly rooms = inject(Rooms);
  private readonly scenes = inject(Scenes);
  protected readonly modes = inject(Modes);
  private readonly actions = inject(ScheduleActions);
  protected readonly session = inject(Session);
  protected readonly dateTime = dateTime;

  protected readonly resource = httpResource<Automations>(() => '/api/automations');
  protected readonly all = latest(this.resource);
  private readonly devices = computed(() => new Map(this.all()?.devices.map((d) => [d.id, d])));
  private readonly named = computed(() => namesOf(this.all(), (id) => this.catalog.of(id), this.session.profile()?.id ?? null, (target) => this.rooms.nameOf(target), this.scenes.nameOf, this.modes.nameOf));
  protected readonly names: Names = {
    words: (id) => this.named().words(id), device: (id) => this.named().device(id), person: (id, device) => this.named().person!(id, device),
    room: (target) => this.named().room!(target), scene: (id) => this.named().scene!(id), house: (id) => this.named().house!(id),
  };

  private readonly pauses = viewChild(PauseBand);
  protected readonly paused = (where: string): boolean => this.pauses()?.places().has(this.devices().get(where)?.placeId ?? where) ?? false;
  /** Il reste quelque chose à mettre en pause. */
  protected readonly mayPause = computed(() => this.session.canManage() && !!(this.scenarios().length || this.schedules().length)
    && !!this.park.places()?.some((p) => !this.pauses()?.places().has(p.id)));

  protected async pause(): Promise<void> {
    if ((await this.dialogs.open(PauseDialog, {})).done) this.pauses()?.reload();
  }

  private readonly ideas = inject(Ideas);
  /** Il faut un appareil pour qu'un automatisme ait un sens. */
  protected readonly mayFind = computed(() => this.session.canManage() && !!this.all()?.devices.length);
  protected readonly choices = computed(() => (this.session.canManage() ? this.ideas.choices(this.all()?.devices ?? []) : []));
  /** La rubrique ouverte n'a rien : les boutons sont au centre. */
  protected readonly bare = computed(() =>
    (this.active() === 'scenarios' && !this.scenarios().length) || (this.active() === 'schedules' && !this.schedules().length));
  protected readonly emptyText = mark('À une heure, certains jours, ou avec le soleil : Kiwibi envoie la commande à votre place.');
  protected readonly noOrder = mark("Aucun de vos appareils n'a de commande à programmer.");

  /** Ce qui vient d'être créé se voit : en haut de sa liste, en couleur. */
  protected readonly freshScenarios = freshIn(() => this.all()?.scenarios.map((one) => one.id) ?? []);
  protected readonly freshSchedules = freshIn(() => this.all()?.schedules.map((one) => one.id) ?? []);

  protected find(): Promise<void> {
    return this.add(() => this.ideas.find());
  }

  protected plan(): Promise<void> {
    return this.add(() => this.ideas.plan(this.all()!.devices));
  }

  private async add(create: () => Promise<boolean>): Promise<void> {
    this.freshScenarios.mark();
    this.freshSchedules.mark();
    if (!(await create())) return;
    this.schedulePages.choose(1);
    this.reload();
  }

  protected readonly scenarios = computed(() => this.freshScenarios.first(this.all()?.scenarios ?? [], (one) => one.id));

  // Une fin de durée se voit sous son réglage, sur la page de l'appareil.
  protected readonly schedules = computed(() => this.freshSchedules.first(this.all()?.schedules ?? [], (one) => one.id).filter((one) => !one.undoes).map((one) => {
    // Une pièce ou une ambiance suit la pause de son lieu, comme un appareil.
    const [device, room] = [this.devices().get(one.deviceId ?? ''), one.room];
    const scene = one.type === sceneOrder;
    const place = room?.placeId ?? device?.placeId ?? this.scenes.find(one.scene)?.placeId ?? '';
    const what = stepText(one, this.names);
    const [name, when] = [
      scene ? what ?? t('Ambiance supprimée') : room ? what ?? t('Pièce supprimée') : `${targetText(one, this.names) ?? ''}, ${what ?? this.names.words(one.deviceId!).order(one.type)?.name ?? one.type}`,
      timetableText(one),
    ];
    return {
      one, name, when, paused: one.enabled && (this.pauses()?.places().has(place) ?? false), result: resultText(one),
      more: t('Autres actions pour {{name}}', { name }),
      actions: (room || scene) && this.session.canManage() ? this.actions.of(one, name, when, () => this.edit(one), () => this.reload()) : null,
      status: !one.enabled
        ? t(' · suspendue')
        : one.nextAt ? t(' · prochaine fois le {{date}}', { date: dateTime(one.nextAt) }) : t(' · terminée'),
      place: place && this.park.placeName(place),
    };
  }));

  /** Une pièce ou une ambiance n'a pas de page : sa programmation s'ouvre ici. */
  protected async edit(schedule: Schedule): Promise<void> {
    if ((await this.dialogs.open(ScheduleDialog, { schedule })).done) this.reload();
  }

  protected readonly schedulePages = localPages(this.schedules);

  private readonly reload = reloader(this.resource);

  constructor() {
    refreshOnChange(this.reload, 1000);
  }

  protected retry(): void {
    this.reload();
  }
}
