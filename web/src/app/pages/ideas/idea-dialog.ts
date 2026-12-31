import { HttpClient, httpResource } from '@angular/common/http';
import { Component, ElementRef, Injector, WritableSignal, afterNextRender, computed, inject, linkedSignal, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { AlertRule, RuleDraft, changeSpans, delayText, ruleText } from '../../core/alerts';
import { Assistant } from '../../core/assistant';
import { Catalog, DeviceReports, Values } from '../../core/catalog';
import { latest } from '../../core/latest';
import { RoomTarget, Rooms } from '../../core/rooms';
import { Park } from '../../core/park';
import { Recipe, lampsOf, obvious, recipes, ruleOf, sameRule, sameScenario, sameSchedule, scenarioOf, subjectsOf } from '../../core/recipes';
import { Automations, ScenarioDevice, lightsOrder, lightsText, namesOf, sentence, stepText, targetText } from '../../core/scenarios';
import { Timetable, everyDay, localZone, offsetChoices, timetableText } from '../../core/schedules';
import { Session } from '../../core/session';
import { firstSilenceMinutes } from '../../core/silence';
import { targetsOf } from '../../core/targets';
import { mark, t } from '../../core/translation';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';
import { Pick } from '../../shared/pick';
import { RecentChange } from '../../shared/recent-change';
import { RecentValues } from '../../shared/recent-values';
import { RoomFields, roomLights } from '../../shared/room-fields';
import { SunNote } from '../../shared/sun-note';
import { TimeField } from '../../shared/time-field';
import { homes } from './homes';
import { IdeaList } from './idea-list';
import { PushOffer } from './push-offer';

/** Ce que la fenêtre laisse à faire une fois fermée : une phrase pour Kiwa, une autre fenêtre, ou l'éditeur. */
export type Next =
  | { to: 'kiwa'; question: string }
  | { to: 'compose' }
  | { to: 'plan'; devices: ScenarioDevice[] }
  | { to: 'rule'; devices: ScenarioDevice[]; draft: RuleDraft };

/** « Trouver une idée », en trois étapes : une idée, ses quelques questions, puis ce qu'elle fera, en clair. */
@Component({
  imports: [DialogFrame, FormsModule, IdeaList, Pick, PushOffer, RecentChange, RecentValues, RoomFields, SunNote, TimeField, TranslatePipe],
  templateUrl: './idea-dialog.html',
})
export class IdeaDialog extends DialogBase {
  /** L'appareil d'où l'on vient : ses idées seulement, et lui déjà choisi. */
  device?: string;
  /** Donné par la page : une fenêtre n'y a pas accès d'elle-même. */
  assistant!: Assistant;
  /** Ce qui reste à faire après la fermeture, si l'idée se règle ailleurs. */
  next?: Next;

  protected readonly steps = [mark('Une idée'), mark('Vos réglages'), mark('Vérifier')];
  protected readonly step = signal(1);
  protected readonly following = mark('Suivant');
  protected readonly activate = mark('Activer');
  protected readonly homes = homes;

  private readonly http = inject(HttpClient);
  private readonly catalog = inject(Catalog);
  private readonly rooms = inject(Rooms);
  private readonly park = inject(Park);
  private readonly session = inject(Session);
  private readonly injector = inject(Injector);
  private readonly title = viewChild<ElementRef<HTMLElement>>('title');

  protected readonly everyDay = everyDay;
  /** L'idée choisie ; sans importance avant la deuxième étape. */
  readonly recipe = signal<Recipe>(recipes[0]);
  protected readonly automations = httpResource<Automations>(() => '/api/automations');
  protected readonly ruleList = httpResource<AlertRule[]>(() => '/api/alert-rules');
  private readonly all = latest(this.automations);
  private readonly reports = latest(httpResource<DeviceReports>(() => '/api/devices/reports'));
  private readonly rules = latest(this.ruleList);
  protected readonly lights = roomLights();
  protected readonly ready = computed(() => !!this.all() && !!this.rules() && !!this.reports() && !!this.lights() && !!this.rooms.all() && !!this.park.places() && this.catalog.ready());

  protected readonly world = computed(() => ({
    devices: this.all()?.devices ?? [], words: (id: string) => this.catalog.of(id), place: (id: string) => this.park.placeName(id), reports: this.reports(), lights: this.lights(),
  }));
  private readonly names = computed(() => namesOf(this.all(), (id) => this.catalog.of(id), this.session.profile()?.id ?? null, (target) => this.rooms.nameOf(target)));
  protected readonly commands = computed(() => this.focused().some((d) => targetsOf(d, this.catalog.of(d.id)).length > 0));
  private readonly focused = () => this.world().devices.filter((d) => d.id === this.device);

  protected readonly subjects = computed(() => subjectsOf(this.recipe(), this.world()));
  protected readonly lamps = computed(() => lampsOf(this.recipe(), this.world()));
  protected readonly subjectKey = this.kept(() => this.known(this.subjects()) ?? obvious(this.subjects(), this.recipe().hint));
  protected readonly lampKey = this.kept(() => this.known(this.lamps()) ?? obvious(this.lamps()));
  /** Ce que porte l'appareil d'où l'on vient, s'il n'y a pas à choisir. */
  private known(list: { key: string; name: string; deviceId: string }[]): string | null {
    return obvious(list.filter((one) => one.deviceId === this.device));
  }

  /** Un choix fait reste, même si la liste des appareils est relue ; une autre idée repart de zéro. */
  private kept<T>(found: () => T | null): WritableSignal<T | null> {
    return linkedSignal<{ recipe: Recipe; found: T | null }, T | null>({
      source: () => ({ recipe: this.recipe(), found: found() }),
      computation: (now, before) => (before?.source.recipe === now.recipe ? before.value : null) ?? now.found,
    });
  }

  protected readonly subject = computed(() => this.subjects().find((one) => one.key === this.subjectKey()) ?? null);
  protected readonly lamp = computed(() => this.lamps().find((one) => one.key === this.lampKey()) ?? null);

  /** « Toute la maison » d'avance, s'il n'y en a qu'une ou si l'on vient d'un appareil. */
  protected readonly room = this.kept<RoomTarget>(() => {
    const all = this.lights() ?? [];
    const mine = all.filter((one) => one.deviceId === this.device);
    const places = [...new Set((mine.length ? mine : all).map((one) => one.placeId))];
    return places.length === 1 ? { placeId: places[0], roomId: null } : null;
  });
  protected readonly quiet: Values = { [lightsOrder]: 'off' };

  /** Prévenir quand la mesure change vite, si la recette le permet. */
  protected readonly fast = linkedSignal({ source: this.recipe, computation: () => false });
  protected readonly threshold = linkedSignal<number | null>(() => (this.fast() ? this.recipe().fast!.size : this.recipe().threshold) ?? null);
  protected readonly minutes = linkedSignal(() => (this.fast() ? this.recipe().fast!.minutes : this.recipe().minutes) ?? 0);
  protected readonly delays = computed(() => (this.fast() ? changeSpans : [5, 10, 15, 30, 60, 120, 240]).map((minutes) => ({ key: minutes, name: delayText(minutes) })));
  /** Pour une lampe allumée : l'éteindre après ces minutes, ou jamais (0) ; et seulement la nuit, si Kiwibi sait quand elle tombe. */
  protected readonly off = linkedSignal(() => this.recipe().off ?? 0);
  protected readonly offs = [
    { key: 0, name: t('Non, la laisser allumée') },
    ...[1, 5, 10, 30, 60].map((minutes) => ({ key: minutes, name: t('Après {{delay}}', { delay: delayText(minutes) }) })),
  ];
  protected readonly nightAsked = computed(() => this.recipe().watch === 'motion');
  private readonly located = (place: string | undefined) => !!this.park.places()?.find((p) => p.id === place)?.position;
  protected readonly night = linkedSignal<{ recipe: Recipe; place?: string }, boolean>({
    source: () => ({ recipe: this.recipe(), place: this.subject()?.placeId }),
    computation: (now, before) => (before?.source.recipe === now.recipe && before.source.place === now.place ? before.value : !this.nightAsked() || this.located(now.place)),
  });
  protected readonly offset = signal(0);
  protected readonly offsets = computed(() => offsetChoices(0).map(({ minutes, name }) => ({ key: minutes, name })));
  protected readonly time = signal('23:00');
  protected readonly sunset = computed(() => this.recipe().code === 'sunset-light');
  protected readonly unit = computed(() => {
    const one = this.subject() ?? this.subjects()[0];
    return one?.signal ? this.catalog.of(one.deviceId).signal(one.signal)?.unit ?? null : null;
  });
  protected readonly question = computed(() =>
    this.recipe().watch === 'opening' ? t('Quelle porte ou fenêtre ?') : this.recipe().watch === 'motion' ? t('Quel détecteur ?') : t('Quel appareil ?'));

  /** Le lieu dont on suit le soleil : celui de la lampe, ou de la porte qui la commande. */
  protected readonly lit = computed(() =>
    this.recipe().makes === 'scenario' ? (this.night() ? this.subject()?.placeId ?? null : null) : this.sunset() ? this.lamp()?.placeId ?? null : null);

  private readonly when = computed((): Timetable => ({
    date: null, days: everyDay, time: this.sunset() ? '' : this.time(), timeZone: localZone(),
    sun: this.sunset() ? 'set' : null, sunOffset: this.sunset() ? this.offset() : 0,
  }));

  /** Ce qui sera créé, la phrase qui le dit, et ce qui le fait déjà. Null tant qu'il manque une réponse. */
  private readonly draft = computed((): { url: string; body: object; text: string; same: string | null } | null => {
    const [recipe, subject, lamp] = [this.recipe(), this.subject(), this.lamp()];
    // Sans position, Kiwibi ne sait pas quand le soleil se couche.
    if (this.lit() && !this.located(this.lit()!)) return null;
    const already = (name: string | null) => (name ? t('« {{name}} » le fait déjà.', { name }) : null);
    if (recipe.makes === 'rule') {
      if (!subject || (recipe.comparison && typeof this.threshold() !== 'number')) return null;
      const draft = ruleOf(recipe, subject, this.threshold(), this.minutes(), this.fast());
      const what = ruleText({ ...draft, elementName: null }, this.catalog.of(subject.deviceId));
      return {
        url: '/api/alert-rules', body: { ...draft, enabled: true }, text: t('{{target}} : {{what}}', { target: subject.name, what }),
        same: already(sameRule(this.rules() ?? [], draft, subject.placeId)),
      };
    }
    const when = this.when();
    if (recipe.room) {
      const [room, name] = [this.room(), this.room() && this.rooms.nameOf(this.room()!)];
      if (!room || !name || !when.time) return null;
      const body = { type: lightsOrder, data: this.quiet, room };
      return {
        url: '/api/schedules', body: { ...body, ...when }, text: `${lightsText(body.data, name)}. ${timetableText(when)}`,
        same: sameSchedule(this.all()?.schedules ?? [], body, when) ? t('Cette commande est déjà programmée à ce moment-là.') : null,
      };
    }
    if (!lamp) return null;
    if (recipe.makes === 'scenario') {
      if (!subject) return null;
      const draft = scenarioOf(recipe, subject, lamp, localZone(), { off: this.off(), night: this.night() });
      return { url: '/api/scenarios', body: draft, text: sentence(draft, this.names()), same: already(sameScenario(this.all()?.scenarios ?? [], draft)) };
    }
    if (!when.sun && !when.time) return null;
    const what = `${stepText(lamp, this.names())}. ${timetableText(when)}`;
    return {
      url: `/api/devices/${encodeURIComponent(lamp.deviceId)}/schedules`, body: { type: lamp.type, data: lamp.data, ...when },
      text: t('{{target}} : {{what}}', { target: targetText(lamp, this.names()), what }),
      same: sameSchedule(this.all()?.schedules ?? [], lamp, when) ? t('Cette commande est déjà programmée à ce moment-là.') : null,
    };
  });
  protected readonly clear = computed(() => this.draft()?.text ?? null);
  protected readonly same = computed(() => this.draft()?.same ?? null);
  protected readonly audience = computed(() => (this.recipe().makes === 'rule' && this.subject() ? this.park.placeName(this.subject()!.placeId) : null));

  protected choose(recipe: Recipe): void {
    if (recipe.opens) {
      // Une idée qui a sa propre fenêtre, remplie d'avance sur un lieu où elle a un sens.
      this.leave({
        to: 'rule', devices: this.world().devices,
        draft: {
          name: '', kind: recipe.opens, placeId: subjectsOf(recipe, this.world())[0]?.placeId ?? null, deviceId: null,
          signal: null, comparison: null, threshold: null, minutes: firstSilenceMinutes,
        },
      });
      return;
    }
    this.recipe.set(recipe);
    this.go(2);
  }

  protected plan(): void {
    this.leave({ to: 'plan', devices: this.focused() });
  }

  protected leave(next: Next): void {
    this.next = next;
    this.close();
  }

  /** Le bouton touché disparaît : le titre de l'étape reprend la main, pour le clavier et les lecteurs d'écran. */
  protected go(step: number): void {
    this.error.set(null);
    this.step.set(step);
    afterNextRender(() => this.title()?.nativeElement.focus(), { injector: this.injector });
  }

  protected async forward(): Promise<void> {
    const plan = this.draft();
    if (this.step() === 1 || !plan || plan.same) return;
    if (this.step() === 2) this.go(3);
    else await this.run(() => firstValueFrom(this.http.post(plan.url, plan.body)));
  }

  protected retry(): void {
    this.automations.reload();
    this.ruleList.reload();
  }
}
