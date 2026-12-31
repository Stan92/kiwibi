import { NgTemplateOutlet } from '@angular/common';
import { HttpClient, httpResource } from '@angular/common/http';
import { Component, DestroyRef, ElementRef, computed, effect, inject, input, signal, untracked, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { AlertKind, delayText } from '../../core/alerts';
import { Catalog, DeviceReports, LastingState, Signal, weekDays } from '../../core/catalog';
import { errorMessage } from '../../core/errors';
import { label, split } from '../../core/elements';
import { latest } from '../../core/latest';
import { Park } from '../../core/park';
import { Rooms, lightsOf } from '../../core/rooms';
import { refreshOnChange, reloader } from '../../core/refresh';
import {
  Automations, Names, ScenarioCondition, ScenarioDevice, ScenarioDraft, ScenarioHours, ScenarioMessage, ScenarioQuestion, ScenarioStep, askIcon, conditionText, draftOf, durationText,
  elementName, emptyCondition, emptyScenario, emptyStep, holds, hoursText, isWait, kindChoices, kindIcon, limitText, lineText, maxConditions, maxSteps, maxWaits, messagePreview, missing,
  modesText, namesOf, peopleText, returnText, sceneOrder, sentence, stepIcon, stepText, whereOf,
} from '../../core/scenarios';
import { ModeTarget, Modes } from '../../core/modes';
import { Scenes } from '../../core/scenes';
import { everyDay, localZone } from '../../core/schedules';
import { Session } from '../../core/session';
import { targetsOf } from '../../core/targets';
import { Toasts } from '../../core/toasts';
import { mark, t } from '../../core/translation';
import { Band } from '../../shared/band';
import { Dialogs } from '../../shared/dialogs';
import { TimeField } from '../../shared/time-field';
import { SunNote } from '../../shared/sun-note';
import { ModeChips } from '../../shared/mode-chips';
import { AskFields } from './ask-fields';
import { ConditionFields } from './condition-fields';
import { ModeFields } from './mode-fields';
import { ScenarioRuns } from './scenario-runs';
import { ScenarioTrialPanel } from './scenario-trial';
import { roomLights } from '../../shared/room-fields';
import { StepFields } from './step-fields';
import { TellFields } from './tell-fields';
import { WaitFields } from './wait-fields';

/** Ce qui peut retenir un scénario. */
type Limit = 'moment' | 'device' | 'mode';
const limitNames: { by: Limit; name: string }[] = [
  { by: 'moment', name: mark('Un moment') }, { by: 'device', name: mark('Un appareil') }, { by: 'mode', name: mark('Le mode') },
];

/** Un bloc : « when », « only », « modes », « if0 » à « if2 », « then0 »…, « next » (une attente sans suite), « back » ou « last ». */
interface Block {
  key: string;
  family: 'when' | 'if' | 'then' | 'tell' | 'after';
  label: string;
  icon: string;
  /** Null : il reste à le remplir. */
  text: string | null;
  detail: string;
}

const capital = (text: string): string => text.charAt(0).toUpperCase() + text.slice(1);

/** Au-dessous, les blocs s'empilent et les réglages s'ouvrent en bas de l'écran. */
const wideFrom = 860;

/** Un scénario, en blocs reliés. Un appui sur un bloc ouvre ses réglages. */
@Component({
  imports: [AskFields, Band, ConditionFields, FormsModule, ModeChips, ModeFields, NgTemplateOutlet, ScenarioRuns, ScenarioTrialPanel, StepFields, SunNote, TellFields, TimeField, TranslatePipe, WaitFields],
  templateUrl: './scenario-editor.html',
})
export class ScenarioEditor {
  /** « new », ou l'identifiant d'un scénario. */
  readonly scenario = input.required<string>();
  /** « ?device= » : l'appareil de départ d'un nouveau scénario. */
  readonly device = input<string>();
  /** Ce que la liste demande de montrer d'emblée : l'essai (« try ») ou ce qui s'est passé (« runs »). */
  readonly show = input<string>();

  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly dialogs = inject(Dialogs);
  private readonly toasts = inject(Toasts);
  private readonly catalog = inject(Catalog);
  private readonly session = inject(Session);
  protected readonly park = inject(Park);
  protected readonly rooms = inject(Rooms);
  protected readonly weekDays = weekDays;
  protected readonly maxSteps = maxSteps;

  protected readonly resource = httpResource<Automations>(() => '/api/automations');
  private readonly reportsResource = httpResource<DeviceReports>(() => '/api/devices/reports');
  protected readonly reports = latest(this.reportsResource);
  private readonly all = latest(this.resource);
  protected readonly lights = roomLights();
  protected readonly scenes = inject(Scenes);
  protected readonly modes = inject(Modes);
  protected readonly devices = computed(() => this.all()?.devices ?? []);
  private readonly known = computed(() => new Map(this.devices().map((d) => [d.id, d])));
  protected readonly me = computed(() => {
    const id = this.session.profile()?.id;
    return this.people().some((p) => p.id === id) ? id! : null;
  });
  private readonly named = computed(() => namesOf(this.all(), (id) => this.catalog.of(id), this.session.profile()?.id ?? null, (target) => this.rooms.nameOf(target), this.scenes.nameOf, this.modes.nameOf));
  protected readonly names: Names = {
    words: (id) => this.named().words(id), device: (id) => this.named().device(id), person: (id, device) => this.named().person!(id, device),
    room: (target) => this.named().room!(target), scene: (id) => this.named().scene!(id), house: (id) => this.named().house!(id),
  };

  protected readonly draft = signal<ScenarioDraft | null>(null);
  protected readonly absent = signal(false);
  /** Ce qui est enregistré, pour savoir s'il y a quelque chose à perdre. */
  private saved = '';
  protected readonly selected = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly todo = computed(() => (this.draft() ? missing(this.draft()!, this.names) : []));
  protected readonly plain = computed(() => (this.draft() && !this.todo().length ? sentence(this.draft()!, this.names) : ''));
  protected readonly words = computed(() => this.catalog.of(this.draft()?.deviceId));
  protected readonly unit = computed(() => this.words().signal(this.draft()?.signal ?? '')?.unit ?? null);
  /** Ce que l'appareil surveillé peut annoncer, et ce qui est déjà choisi s'il ne l'annonce plus. */
  protected readonly measures = computed(() => this.signals('measure', this.draft()?.deviceId, this.draft()?.signal));
  protected readonly events = computed(() => this.signals('event', this.draft()?.deviceId, this.draft()?.signal));
  /** Les sortes de déclencheur, grisées quand l'appareil n'a ni mesure ni événement à proposer. */
  protected readonly kinds = computed(() => {
    const deviceId = this.draft()?.deviceId;
    // Un état ne se propose que si la carte porte des éléments qui en ont.
    return kindChoices.filter((choice) => choice.kind !== 'mode').map((choice) => ({ ...choice, possible: this.possible(choice.kind, deviceId) }))
      .filter((choice) => choice.kind !== 'state' || choice.possible || this.draft()?.kind === 'state');
  });
  protected readonly impossible = computed(() => this.kinds().filter((k) => !k.possible && k.kind !== 'state').map((k) => k.kind));

  /** Les états que l'appareil surveillé annonce, les valeurs de celui qui est choisi, et ce qui peut le porter. */
  protected readonly states = computed(() => this.statesOf(this.draft()?.deviceId));
  protected readonly values = computed(() => this.states().find((s) => s.code === this.draft()?.signal)?.values ?? []);
  protected readonly watchable = computed(() => {
    const [draft, kind] = [this.draft(), split(this.draft()?.signal ?? '')?.kind ?? ''];
    const name = this.words().kind(kind)?.name ?? '';
    return (this.known().get(draft?.deviceId ?? '')?.elements ?? []).filter((e) => e.kind === kind).map((e) => ({ id: e.id, name: label(e, name) }));
  });

  /** Celles qui ont accès au lieu de l'appareil surveillé : elles seules peuvent être prévenues. */
  protected readonly people = computed(() => (this.all()?.people ?? []).filter((p) => p.placeIds.includes(this.placeId())));
  protected readonly placeId = computed(() => this.known().get(this.draft()?.deviceId ?? '')?.placeId ?? this.draft()?.placeId ?? '');
  /** « Seulement si » : à tout moment de la journée, à certaines heures, ou la nuit. */
  protected readonly moment = signal<'day' | 'hours' | 'night'>('day');

  protected readonly savedName = computed(() => this.all()?.scenarios.find((s) => s.id === this.scenario())?.name ?? '');
  protected readonly online = (device: string): boolean | undefined => this.known().get(device)?.online;

  /** Il reste de la place pour une commande ou un message, pour une attente. */
  private readonly mayAct = computed(() => (this.draft()?.steps.filter((s) => !isWait(s)).length ?? 0) < maxSteps);
  private readonly mayPause = computed(() => this.draft()!.steps.filter(isWait).length < maxWaits);

  /** Les blocs, de haut en bas, chacun avec la place où ajouter une étape avant lui. */
  protected readonly blocks = computed<(Block & { before: number | null })[]>(() => {
    const draft = this.draft();
    if (!draft) return [];
    const { only, steps, after } = draft;
    const conditions = draft.conditions ?? [];
    // Avant la première étape se place aussi « Seulement si » : la frise n'a qu'un chemin.
    const free = this.mayAct() || this.mayPause();
    const first = free || !this.limited() ? 0 : null;
    const blocks: (Block & { before: number | null })[] = [{
      key: 'when', family: 'when', label: t('Quand'), icon: kindIcon(draft.kind), text: conditionText(draft, this.names),
      detail: [this.where(draft.deviceId), durationText(draft)].filter(Boolean).join(' · '), before: null,
    }];
    if (only) {
      blocks.push({
        key: 'only', family: 'if', label: t('Seulement si'), icon: only.night ? 'bi-moon-stars' : 'bi-calendar-week', text: hoursText(only),
        detail: t('Sinon, rien ne part'), before: first,
      });
    }
    const modes = draft.modes ?? [];
    if (modes.length || this.selected() === 'modes') {
      blocks.push({
        key: 'modes', family: 'if', label: only ? t('Et seulement si') : t('Seulement si'), icon: 'bi-house-heart', text: modes.length ? capital(modesText(modes)) : null,
        detail: t('Sinon, rien ne part'), before: first,
      });
    }
    conditions.forEach((one, i) => blocks.push({
      key: `if${i}`, family: 'if', label: only || modes.length || i ? t('Et seulement si') : t('Seulement si'), icon: 'bi-funnel', text: limitText(one, this.names),
      detail: this.where(one.deviceId), before: first,
    }));
    (steps.length ? steps : [null]).forEach((step, i) =>
      blocks.push({ ...this.block(`then${i}`, !i ? t('Alors') : steps[i - 1].ask ? t('Si la réponse est Oui') : isWait(steps[i - 1]) ? t('Puis') : t('Et aussi'), step), before: !step ? null : i ? (free ? i : null) : first }));
    const open = steps.length > 0 && holds(steps.at(-1)!);
    if (open) blocks.push({ key: 'next', family: 'then', label: steps.at(-1)!.ask ? t('Si la réponse est Oui') : t('Et ensuite ?'), icon: 'bi-plus-lg', text: null, detail: '', before: null });
    if (after) {
      const lasting = draft.kind === 'state';
      blocks.push(
        {
          key: 'back', family: 'after', label: t('Et après, quand'), icon: 'bi-arrow-return-left', text: returnText(draft, this.names),
          detail: lasting ? t('Le même état') : t('La même mesure'), before: steps.length && free && !open ? steps.length : null,
        },
        { ...this.block('last', t('Alors'), after.step), before: null },
      );
    }
    return blocks;
  });
  /** À la fin : une étape de plus, puis « Et après ». */
  protected readonly atEnd = computed(() => {
    const draft = this.draft();
    return draft && !draft.after && draft.steps.length && !holds(draft.steps.at(-1)!) && (this.mayAct() || this.mayPause()) ? draft.steps.length : null;
  });
  protected readonly mayReturn = computed(() => {
    const draft = this.draft();
    return !!draft?.steps.length && !draft.after && (draft.kind === 'measure' || draft.kind === 'state');
  });

  private readonly frame = viewChild<ElementRef<HTMLElement>>('frame');
  private readonly panel = viewChild<ElementRef<HTMLElement>>('panel');
  protected readonly wide = signal(false);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;

  constructor() {
    // Une seule fois, quand le scénario est lu.
    const shown = effect(() => {
      if (!this.draft()) return;
      shown.destroy();
      untracked(() => {
        if (this.show() === 'try' && !this.todo().length) this.open('try');
        if (this.show() === 'runs') setTimeout(() => this.host.querySelector('kiwibi-scenario-runs')?.scrollIntoView({ block: 'start' }));
      });
    });
    const reload = reloader(this.resource);
    refreshOnChange(reload, 1000);

    // Le brouillon part de ce qui est enregistré, une seule fois : une relecture n'efface pas une saisie.
    effect(() => {
      const [all, wanted] = [this.all(), this.scenario()];
      if (!all || untracked(this.draft)) return;
      const found = wanted === 'new' ? emptyScenario() : all.scenarios.find((s) => s.id === wanted);
      this.absent.set(!found);
      if (!found) return;
      const start = wanted === 'new' ? this.known().get(this.device() ?? '') : undefined;
      // Ce que l'appareil de départ sait annoncer décide du déclencheur proposé.
      if (start && ((!this.reports() && !this.reportsResource.error()) || !this.catalog.ready())) return;
      untracked(() => {
        this.draft.set(structuredClone(draftOf(found)));
        if (start) this.startWith(start);
        this.saved = JSON.stringify(this.draft());
        if (wanted === 'new') this.selected.set('when');
      });
    });

    const watch = new ResizeObserver(([entry]) => this.wide.set(entry.contentRect.width >= wideFrom));
    effect(() => {
      const frame = this.frame()?.nativeElement;
      watch.disconnect();
      if (frame) watch.observe(frame);
    });
    inject(DestroyRef).onDestroy(() => watch.disconnect());
  }

  /** L'appareil d'où l'on vient déclenche le scénario ; s'il n'annonce rien et se commande, il en est la première étape. */
  private startWith(device: ScenarioDevice): void {
    const speaks = (['measure', 'event', 'state'] as AlertKind[]).some((kind) => this.possible(kind, device.id));
    if (speaks || !targetsOf(device, this.catalog.of(device.id)).length) this.chooseDevice(device.id);
    else this.patch({ steps: [{ ...emptyStep(), deviceId: device.id }] });
  }

  private where(id: string): string {
    const device = this.known().get(id);
    return device ? `${device.name} · ${this.rooms.where(device)}` : '';
  }

  private block(key: string, label: string, step: ScenarioStep | null): Block {
    const draft = this.draft()!;
    if (!step) return { key, family: 'then', label, icon: 'bi-plus-lg', text: null, detail: '' };
    if (isWait(step)) {
      return {
        key, family: 'if', label: t('Attendre'), icon: 'bi-hourglass-split', text: lineText(step, draft, this.names) && delayText(step.wait!),
        detail: t('Repart de zéro si cela se reproduit'),
      };
    }
    if (step.ask) {
      const who = peopleText(step.ask, whereOf(draft), this.names);
      return {
        key, family: 'tell', label: t("Demander d'abord"), icon: askIcon, text: lineText(step, draft, this.names) && t('« {{text}} »', { text: step.ask.text.trim() }),
        detail: [who && capital(who), t('Sans réponse en {{delay}} : rien', { delay: delayText(step.ask.minutes) })].filter(Boolean).join(' · '),
      };
    }
    if (step.message) {
      return {
        key, family: 'tell', label: t('Prévenir'), icon: 'bi-chat-dots', text: lineText(step, draft, this.names) && t('« {{text}} »', { text: step.message.text.trim() }),
        detail: capital(peopleText(step.message, whereOf(draft), this.names) ?? ''),
      };
    }
    if (step.room) {
      const count = lightsOf(this.lights() ?? [], step.room).length;
      return {
        key, family: 'then', label, icon: stepIcon(step, this.names).icon, text: stepText(step, this.names),
        detail: !this.lights() ? '' : count === 1 ? t("1 lumière aujourd'hui") : count ? t("{{count}} lumières aujourd'hui", { count }) : t("Aucune lumière aujourd'hui"),
      };
    }
    if (step.mode) return { key, family: 'then', label, icon: stepIcon(step, this.names).icon, text: stepText(step, this.names), detail: t('Avec son ambiance et ses alertes') };
    if (step.type === sceneOrder) {
      const place = this.scenes.find(step.scene)?.placeId;
      return { key, family: 'then', label, icon: stepIcon(step, this.names).icon, text: stepText(step, this.names), detail: place ? this.park.placeName(place) ?? '' : '' };
    }
    return {
      key, family: 'then', label, icon: stepIcon(step, this.names).icon, text: stepText(step, this.names),
      detail: [elementName(step, this.names), this.where(step.deviceId)].filter(Boolean).join(' · '),
    };
  }

  /** Où va l'étape qu'on est en train d'ajouter : sa place parmi les autres, ou celle de « Et après ». */
  private readonly at = signal<number | 'last'>(0);
  protected readonly full = computed(() => this.at() !== 'last' && !this.mayAct());
  protected readonly mayWait = computed(() => this.at() !== 'last' && this.mayPause());
  /** Une question au plus par scénario. */
  protected readonly mayAsk = computed(() => this.at() !== 'last' && !this.draft()?.steps.some((s) => s.ask));
  protected readonly mayCheck = computed(() => (this.draft()?.conditions?.length ?? 0) < maxConditions);
  /** Le lieu du déclencheur se sert des modes, et le mode n'y joue pas déjà un rôle. */
  private readonly mayMode = computed(() => this.draft()?.kind !== 'mode' && !this.draft()?.modes?.length && this.modes.uses(this.placeId()));
  /** « Seulement si » a déjà son moment, son mode et tous ses appareils. */
  private readonly limited = computed(() => !!this.draft()?.only && !this.mayCheck() && !this.mayMode());
  protected readonly mayLimit = computed(() => this.at() === 0 && !this.limited());
  /** « Seulement si » vient d'être ajouté : on peut encore passer du moment à un appareil, ou au mode. */
  private readonly added = signal<string | null>(null);
  protected readonly switches = computed(() => {
    const key = this.selected();
    if (!key || key !== this.added()) return [];
    const may: Record<Limit, boolean> = { moment: !this.draft()?.only, device: this.mayCheck(), mode: this.mayMode() };
    return limitNames.filter(({ by }) => by === this.limitOf(key) || may[by]);
  });
  protected readonly limitOf = (key: string): Limit => (key === 'only' ? 'moment' : key === 'modes' ? 'mode' : 'device');

  /** Propose ce qui peut s'ajouter à cette place. */
  protected offer(at: number | 'last'): void {
    this.at.set(at);
    this.open('add');
  }

  /** Un bloc vide demande d'abord ce qu'il doit faire. */
  protected press(key: string): void {
    const { steps, after } = this.draft()!;
    if (key === 'then0' && !steps.length) this.offer(0);
    else if (key === 'next') this.offer(steps.length);
    else if (key === 'last' && !after?.step) this.offer('last');
    else this.open(key);
  }

  protected add(what: 'command' | 'scene' | 'message' | 'mode' | 'wait' | 'ask' | 'only'): void {
    const [draft, at] = [this.draft()!, this.at()];
    if (what === 'only') return this.limit(!draft.only ? 'moment' : this.mayCheck() ? 'device' : 'mode');
    const step: ScenarioStep = what === 'command' ? emptyStep() : what === 'scene' ? { ...emptyStep(), type: sceneOrder } : what === 'mode' ? { ...emptyStep(), mode: { placeId: this.house(), mode: 'away' } } : what === 'wait' ? { ...emptyStep(), wait: 5 } : what === 'ask' ? { ...emptyStep(), ask: { people: null, text: '', minutes: 15 } } : { ...emptyStep(), message: { people: this.me() ? [this.me()!] : null, text: '' } };
    if (at === 'last') this.patch({ after: { ...draft.after!, step } });
    else this.patch({ steps: [...draft.steps.slice(0, at), step, ...draft.steps.slice(at)] });
    this.open(at === 'last' ? 'last' : `then${at}`);
  }

  /** Le lieu proposé d'abord : celui du déclencheur, s'il se sert des modes. */
  private house(): string {
    return this.modes.uses(this.placeId()) ? this.placeId() : this.modes.used()[0].placeId;
  }

  /** Ajoute « Seulement si » : un moment, un appareil, ou le mode de la maison. */
  private limit(by: Limit): void {
    const conditions = this.draft()!.conditions ?? [];
    const key = by === 'moment' ? 'only' : by === 'mode' ? 'modes' : `if${conditions.length}`;
    this.patch(by === 'mode' ? { modes: ['present'] } : by === 'moment' ? { only: { days: everyDay, from: null, to: null, timeZone: localZone(), night: false } } : { conditions: [...conditions, emptyCondition()] });
    this.added.set(key);
    this.open(key);
  }

  /** L'autre sorte, à la place de celle qui vient d'être ajoutée. */
  protected limitBy(by: Limit): void {
    if (by === this.limitOf(this.selected()!)) return;
    this.remove();
    this.limit(by);
  }

  protected addReturn(): void {
    this.patch({ after: { threshold: null, step: null } });
    this.open('back');
  }

  protected open(key: string): void {
    const only = this.draft()?.only;
    if (key === 'only') this.moment.set(only?.night ? 'night' : only?.from || only?.to ? 'hours' : 'day');
    this.selected.set(key);
    // Le clavier et les lecteurs d'écran suivent.
    setTimeout(() => this.panel()?.nativeElement.focus({ preventScroll: true }));
  }

  protected shut(): void {
    const [key, at] = [this.selected(), this.at()];
    this.selected.set(null);
    this.added.set(null);
    // Le « + » d'où l'on vient ; à défaut, le bloc encore vide.
    const from = key !== 'add' ? [key] : [`add${at}`, at === 'last' ? 'last' : `then${at}`];
    const find = (block: string | null) => this.host.querySelector<HTMLElement>(`[data-block="${block}"]`);
    setTimeout(() => (find(from[0]) ?? find(from[1] ?? 'next') ?? find('next'))?.focus({ preventScroll: true }));
  }

  protected patch(changes: Partial<ScenarioDraft>): void {
    this.error.set(null);
    this.draft.update((draft) => draft && { ...draft, ...changes });
  }

  protected asNumber(text: string): number | null {
    return text.trim() === '' || !Number.isFinite(+text) ? null : +text;
  }

  private signals(kind: AlertKind, deviceId: string | undefined, chosen?: string | null): Signal[] {
    if ((kind !== 'measure' && kind !== 'event') || !deviceId) return [];
    const reported = this.catalog.reported(this.reports(), kind, deviceId);
    const kept = chosen && this.draft()?.kind === kind && !reported.some((s) => s.code === chosen) ? this.words().signal(chosen) : undefined;
    return kept ? [...reported, kept] : reported;
  }

  private possible(kind: AlertKind, deviceId: string | undefined): boolean {
    if (kind === 'state') return this.statesOf(deviceId).length > 0;
    return (kind !== 'measure' && kind !== 'event') || this.signals(kind, deviceId).length > 0;
  }

  private statesOf(deviceId: string | undefined): LastingState[] {
    const kinds = new Set(this.known().get(deviceId ?? '')?.elements.map((e) => e.kind));
    return deviceId ? this.catalog.of(deviceId).lasting().filter((s) => kinds.has(split(s.code)!.kind)) : [];
  }

  protected readonly entered = computed<ModeTarget>(() => ({ placeId: this.draft()?.placeId ?? '', mode: (this.draft()?.state ?? 'away') as ModeTarget['mode'] }));

  /** Un appareil, ou le mode de la maison : l'un repart de zéro quand l'autre est choisi. */
  protected startFrom(source: 'device' | 'mode'): void {
    if ((source === 'mode') === (this.draft()!.kind === 'mode')) return;
    const none = { deviceId: '', signal: null, threshold: null, minutes: 0, element: null, after: null };
    this.patch(source === 'mode'
      ? { ...none, kind: 'mode', placeId: this.house(), state: 'away', comparison: null, modes: [] }
      : { ...none, kind: 'measure', placeId: null, state: null, comparison: 'above' });
  }

  protected setMode(mode: ModeTarget): void {
    this.setStep({ ...emptyStep(), mode });
  }

  /** Un autre état commence par sa première valeur, sur n'importe quel élément. */
  protected chooseState(code: string | undefined, deviceId = this.draft()!.deviceId): void {
    this.patch({ signal: code ?? null, state: this.statesOf(deviceId).find((s) => s.code === code)?.values[0]?.code ?? null, element: null });
  }

  /** Une autre sorte de déclencheur repart de zéro, sauf l'appareil : la première mesure, ou le premier événement, est choisi. */
  protected chooseKind(kind: AlertKind): void {
    const draft = this.draft()!;
    if (draft.kind === kind || !this.possible(kind, draft.deviceId)) return;
    const measured = kind === 'measure';
    this.patch({
      kind, signal: this.signals(kind, draft.deviceId)[0]?.code ?? null, threshold: null, comparison: measured ? 'above' : null,
      minutes: kind === 'offline' ? 10 : 0, state: null, element: null, after: null,
    });
    if (kind === 'state') this.chooseState(this.statesOf(draft.deviceId)[0]?.code);
  }

  /** Un autre appareil garde ce qui a un sens pour lui ; sinon, la première sorte qu'il permet. */
  protected chooseDevice(deviceId: string): void {
    const { kind, signal } = this.draft()!;
    this.patch({ deviceId });
    if (!deviceId) return;
    if (!this.possible(kind, deviceId)) {
      this.chooseKind((['measure', 'event', 'state', 'offline'] as AlertKind[]).find((k) => this.possible(k, deviceId))!);
      return;
    }
    // Les éléments d'une autre carte ne sont pas les mêmes.
    if (kind === 'state') this.chooseState((this.statesOf(deviceId).find((s) => s.code === signal) ?? this.statesOf(deviceId)[0]).code);
    const signals = this.signals(kind, deviceId);
    if (signals.length && !signals.some((s) => s.code === signal)) this.patch({ signal: signals[0].code, threshold: null });
  }

  protected chooseMoment(moment: 'day' | 'hours' | 'night'): void {
    this.moment.set(moment);
    this.hours({ night: moment === 'night', from: moment === 'hours' ? '18:00' : null, to: moment === 'hours' ? '23:00' : null });
  }

  protected hours(changes: Partial<ScenarioHours>): void {
    this.patch({ only: { ...this.draft()!.only!, ...changes } });
  }

  protected toggleDay(day: string): void {
    const { days } = this.draft()!.only!;
    this.hours({ days: days.includes(day) ? days.replace(day, '') : [...days, day].sort().join('') });
  }

  /** La commande ouverte dans le panneau, s'il y en a une. */
  protected readonly step = computed<ScenarioStep | null>(() => {
    const [draft, key] = [this.draft(), this.selected()];
    if (!draft || !key) return null;
    return key === 'last' ? (draft.after?.step ?? null) : key.startsWith('then') ? (draft.steps[+key.slice(4)] ?? null) : null;
  });

  /** La condition ouverte dans le panneau, et les appareils qui peuvent en porter une. */
  protected readonly condition = computed<ScenarioCondition | null>(() => {
    const key = this.selected();
    return key?.startsWith('if') ? (this.draft()?.conditions?.[+key.slice(2)] ?? null) : null;
  });
  // Hors ligne, l'appareil surveillé ne dira plus rien de lui.
  protected readonly checkable = computed(() => this.devices().filter((d) => this.draft()?.kind !== 'offline' || d.id !== this.draft()?.deviceId));

  protected setCondition(condition: ScenarioCondition): void {
    const at = +this.selected()!.slice(2);
    this.patch({ conditions: this.draft()!.conditions!.map((old, i) => (i === at ? condition : old)) });
  }

  /** Son message, s'il s'agit d'un message, et ce qui en sera reçu. */
  protected readonly message = computed(() => this.step()?.message ?? null);
  protected readonly preview = computed(() => messagePreview((this.message() ?? this.step()?.ask)?.text.trim() ?? '', this.draft()!, this.names));

  protected readonly waited = computed(() => !!this.step() && isWait(this.step()!));
  protected setWait(minutes: number): void {
    this.setStep({ ...emptyStep(), wait: minutes });
  }

  protected setMessage(message: ScenarioMessage): void {
    this.setStep({ ...emptyStep(), message });
  }

  protected setAsk(ask: ScenarioQuestion): void {
    this.setStep({ ...emptyStep(), ask });
  }

  protected setStep(step: ScenarioStep): void {
    const { steps, after } = this.draft()!;
    const key = this.selected()!;
    if (key === 'last') this.patch({ after: { ...after!, step } });
    else this.patch({ steps: steps.map((old, i) => (i === +key.slice(4) ? step : old)) });
  }

  protected readonly removable = computed(() => !['when', 'add', 'try'].includes(this.selected() ?? ''));

  protected remove(): void {
    const key = this.selected()!;
    if (key === 'only') this.patch({ only: null });
    else if (key === 'modes') this.patch({ modes: [] });
    else if (key.startsWith('if')) this.patch({ conditions: this.draft()!.conditions!.filter((_, i) => i !== +key.slice(2)) });
    else if (key === 'back') this.patch({ after: null });
    else if (key === 'last') this.patch({ after: { ...this.draft()!.after!, step: null } });
    else this.patch({ steps: this.draft()!.steps.filter((_, i) => i !== +key.slice(4)) });
    this.selected.set(null);
  }

  protected async save(): Promise<void> {
    if (this.busy() || this.todo().length) return;
    this.busy.set(true);
    this.error.set(null);
    const draft = this.draft()!;
    try {
      await firstValueFrom(this.scenario() === 'new'
        ? this.http.post('/api/scenarios', draft) : this.http.put(`/api/scenarios/${this.scenario()}`, draft));
      this.saved = JSON.stringify(draft);
      this.toasts.success(t('Scénario enregistré.'));
      const { link, params } = this.origin();
      await this.router.navigate([link], { queryParams: params });
    } catch (error) {
      this.error.set(errorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }

  /** D'où l'on vient, et où l'on retourne : la fiche de l'appareil, ou la liste. */
  protected readonly origin = computed(() => {
    const from = this.devices().find((d) => d.id === this.device());
    return from
      ? { name: from.name, link: '/devices/' + from.id, params: { tab: 'automations' } }
      : { name: t('Automatismes'), link: '/automations', params: { tab: 'scenarios' } };
  });

  /** Faux s'il faut rester : on ne perd pas une saisie sans le vouloir. */
  async mayLeave(): Promise<boolean> {
    const draft = this.draft();
    // Une session finie mène à la page de connexion : rien à demander.
    if (!draft || !this.session.signedIn() || JSON.stringify(draft) === this.saved) return true;
    return this.dialogs.confirm(
      t('Quitter sans enregistrer'), t('Ce que vous avez changé dans ce scénario sera perdu.'), t('Quitter'), async () => {},
    );
  }
}
