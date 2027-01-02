import { NgTemplateOutlet } from '@angular/common';
import { Component, ElementRef, Injector, afterNextRender, computed, effect, inject, input, linkedSignal, untracked, viewChild } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { Assistant } from '../../core/assistant';
import { HomeWay, Passage, SensorWork, WayCode, guides, readProgress, saveProgress } from '../../core/guides';
import { Home, Homes, addable } from '../../core/homes';
import { language } from '../../core/locale';
import { refreshOnChange } from '../../core/refresh';
import { SensorAccess, Sensors } from '../../core/sensors';
import { Session } from '../../core/session';
import { mark, t } from '../../core/translation';
import { Band } from '../../shared/band';
import { CopyField } from '../../shared/copy-field';
import { DeviceActions } from '../devices/device-actions';
import { SensorActions } from '../sensors/sensor-actions';
import { GuideScheme } from './guide-scheme';
import { GuideSensor } from './guide-sensor';

/**
 * Un guide : comment ça marche, ce qu'il faut, puis une étape par écran. Le chemin et l'étape sont dans l'adresse :
 * « Précédent » du navigateur marche, et une étape se partage.
 */
@Component({
  imports: [Band, CopyField, GuideScheme, GuideSensor, NgTemplateOutlet, RouterLink, TranslatePipe],
  templateUrl: './guide.html',
})
export class GuidePage {
  readonly guideCode = input.required<string>({ alias: 'guide' });
  readonly way = input<string>();
  readonly askedStep = input<string | undefined>(undefined, { alias: 'step' });

  protected readonly session = inject(Session);
  protected readonly assistant = inject(Assistant);
  protected readonly homes = inject(Homes);
  protected readonly sensors = inject(Sensors);
  private readonly actions = inject(SensorActions);
  private readonly deviceActions = inject(DeviceActions);
  private readonly router = inject(Router);
  private readonly injector = inject(Injector);
  private readonly title = viewChild<ElementRef<HTMLElement>>('title');

  protected readonly guide = computed(() => guides.find((guide) => guide.code === this.guideCode()));
  /** Le chemin choisi. Quand il n'y en a qu'un, rien à choisir. */
  protected readonly chosen = computed(() => {
    const ways = this.guide()?.ways ?? [];
    return ways.length === 1 ? ways[0] : ways.find((way) => way.code === this.way());
  });
  /** Le film ne se charge qu'à la demande, sans passer par le programme de fond : Safari le lit par morceaux. */
  protected readonly film = computed(() => {
    const guide = this.guide();
    return guide?.film ? { code: guide.code, seconds: guide.film } : this.chosen()?.film;
  });
  protected readonly watching = linkedSignal<string | undefined, boolean>({ source: () => this.film()?.code, computation: () => false });
  protected readonly source = computed(() => `films/${this.film()?.code}-${language()}.mp4?ngsw-bypass`);
  /** L'accès créé dans ce guide, gardé d'une étape à l'autre : le serveur ne le redonne pas. */
  protected readonly access = linkedSignal<string, SensorAccess | null>({ source: this.guideCode, computation: () => null });
  protected readonly current = computed(() => {
    const way = this.chosen();
    const number = Number(this.askedStep());
    const step = way?.steps[number - 1];
    return way && step ? { way, number, step } : null;
  });
  /** Cette étape a des commandes à taper : un téléphone n'est pas le bon endroit pour les copier. */
  protected readonly typed = computed(() => !!this.current()?.step.text.some((part) => 'copy' in part && !part.copy.startsWith('http')));
  /** L'étape où l'on s'était arrêté, si ce n'est pas la première. */
  protected readonly resume = computed(() => {
    const kept = readProgress(this.guideCode());
    return kept && kept.way === this.chosen()?.code && kept.step > 1 && kept.step <= (this.chosen()?.steps.length ?? 0) ? kept.step : null;
  });

  protected readonly linked = mark('« {{name}} » est relié à Kiwibi.');
  protected readonly waiting = mark("« {{name}} » n'est pas connecté.");
  protected readonly prepare = mark('Préparer la liaison');
  protected readonly another = mark('En relier un autre');
  /** Pourquoi la liaison ne peut pas se préparer ici. */
  protected readonly closed = computed(() => (!this.session.canManage() || !this.session.member()
    ? mark('Seul un administrateur peut relier un appareil à Kiwibi.')
    : this.sensors.open() ? mark("Ce Kiwibi ne reçoit pas encore par une adresse web (HTTPS). Demandez à la personne qui l'a installé.")
      : mark("Ce Kiwibi n'est pas réglé pour recevoir des appareils du commerce. Demandez à la personne qui l'a installé.")));
  /** Cette étape demande que Kiwibi reçoive des appareils du commerce, parfois par une adresse web. */
  protected readonly ready = computed(() => {
    const way = this.current()?.way;
    return way?.steps.some((step) => step.web || step.does === 'relay') ? this.sensors.web() : this.sensors.open();
  });
  protected readonly arrivals = computed(() => (this.homes.all() ?? []).filter((home) => home.listed).map((home) => {
    const count = addable(home).length;
    const taken = home.devices.some((one) => one.deviceId);
    return {
      home, some: count > 0, icon: count || taken ? 'bi-check-circle' : 'bi-hourglass-split',
      text: count === 1 ? t('1 appareil à ajouter depuis « {{name}} ».', { name: home.name })
        : count ? t('{{count}} appareils à ajouter depuis « {{name}} ».', { count, name: home.name })
          : taken ? t('Tous les appareils de « {{name}} » sont dans Kiwibi.', { name: home.name })
            : t('« {{name}} » est relié, et attend son premier appareil.', { name: home.name }),
    };
  }));

  constructor() {
    refreshOnChange(this.homes.reload, 1000);
    let shown: string | null = null;
    effect(() => {
      const now = this.current();
      const key = now ? `${now.way.code} ${now.number}` : '';
      if (now) saveProgress(this.guideCode(), now.way.code, now.number);
      // D'une étape à l'autre : en haut, et le lecteur d'écran lit le nouveau titre.
      if (shown !== null && shown !== key) untracked(() => afterNextRender(() => {
        window.scrollTo({ top: 0 });
        this.title()?.nativeElement.focus({ preventScroll: true });
      }, { injector: this.injector }));
      shown = key;
    });
  }

  protected said(part: Passage): string | null {
    return 'say' in part ? part.say : null;
  }

  protected gestures(part: Passage): string[] | null {
    return 'list' in part ? part.list : null;
  }

  protected command(part: Passage) {
    return 'copy' in part ? part : null;
  }

  protected take(way: WayCode): void {
    void this.router.navigate([], { queryParams: { way }, replaceUrl: true });
  }

  protected sensorWork(action: string): SensorWork | null {
    return action === 'sensor' || action === 'values' || action === 'sort' || action === 'allow' ? action : null;
  }

  protected next(): void {
    const now = this.current()!;
    void this.router.navigate([], { queryParams: { way: now.way.code, step: now.number + 1 } });
  }

  protected async addCard(): Promise<void> {
    await this.deviceActions.edit(null);
  }

  protected async link(way: WayCode): Promise<void> {
    await this.actions.addHome(way as HomeWay);
  }

  protected async linkRelay(): Promise<void> {
    const shown = await this.actions.addRelay();
    if (shown) this.next();
  }

  protected async renew(home: Home, way: WayCode): Promise<void> {
    await this.actions.renew(home, true, way as HomeWay);
    this.homes.reload();
  }

  protected async choose(home: Home): Promise<void> {
    await this.actions.admitThings(home);
  }

  protected ask(step: string): void {
    this.assistant.want(t('Dans le guide « {{guide}} », je bloque à l\'étape « {{step}} ».', { guide: t(this.guide()!.name), step: t(step) }));
  }

  protected finish(): void {
    saveProgress(this.guideCode(), this.chosen()?.code ?? '', 0);
    void this.router.navigate([this.guide()?.end ?? '/devices']);
  }
}
