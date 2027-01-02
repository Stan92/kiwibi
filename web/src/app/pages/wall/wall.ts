import { NgTemplateOutlet } from '@angular/common';
import { HttpErrorResponse, httpResource } from '@angular/common/http';
import { Component, DOCUMENT, OnDestroy, OnInit, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { SwUpdate } from '@angular/service-worker';
import { TranslatePipe } from '@ngx-translate/core';
import { filter, first } from 'rxjs';
import { CatalogContent, everyWord } from '../../core/catalog';
import { Clock } from '../../core/clock';
import { errorMessage } from '../../core/errors';
import { faultIcon, faultName } from '../../core/faults';
import { ago } from '../../core/format';
import { latest } from '../../core/latest';
import { language, locale } from '../../core/locale';
import { LiveLink } from '../../core/live-link';
import { Session } from '../../core/session';
import { t } from '../../core/translation';
import { WallDevice, WallView, WallWeather, apple, installed, isNight, wallHome, weatherIcon } from '../../core/walls';
import { WallButton, WallSaid } from './wall-button';
import { WallChart } from './wall-chart';
import { WallInstall } from './wall-install';
import { WallLive } from './wall-live';
import { WallPhoto } from './wall-photo';
import { WallMode } from './wall-mode';
import { WallScene } from './wall-scene';

/** Relue de toute façon : la liaison en direct peut manquer un changement, et le serveur note ainsi que l'écran vit. */
const SAFETY_RELOAD = 5 * 60_000;
const WEATHER_RELOAD = 30 * 60_000;
/** Une nouvelle version de Kiwibi est chargée après une minute sans geste. */
const IDLE_BEFORE_UPDATE = 60_000;
/** Le temps pendant lequel le cadre d'une caméra dit que quelqu'un est passé. */
const JUST_PASSED = 60_000;

/**
 * L'écran mural, sur une tablette au mur : une seule page, sans menu, lisible de loin. Il a sa propre session, sans
 * profil ; tout ce qu'il lit lui est permis une à une par le serveur. Il reste allumé, passe en nuit, survit aux
 * coupures et se met à jour seul.
 */
@Component({
  selector: 'kiwibi-wall-page',
  imports: [FormsModule, NgTemplateOutlet, TranslatePipe, WallButton, WallChart, WallInstall, WallLive, WallMode, WallPhoto, WallScene],
  // La nuit, la caméra se regarde en pleine lumière.
  host: { class: 'kb-wall', '[class.kb-wall-night]': 'night() && !watched()', '[class.kb-wall-watching]': '!!watched()' },
  template: `
    @switch (state()) {
      @case ('starting') {
        <p class="kb-wall-message">{{ 'Ouverture de l\\'écran…' | translate }}</p>
      }
      @case ('unlinked') {
        <div class="kb-wall-message">
          <i class="bi bi-display" aria-hidden="true"></i>
          <h1 class="h2">{{ "Cet écran n'est pas relié" | translate }}</h1>
          <p>{{ 'Dans Kiwibi, page « Écrans muraux », touchez « Relier une tablette » : scannez le QR code ou tapez le code ici.' | translate }}</p>
          <form class="kb-wall-code" (ngSubmit)="typed()">
            <label class="visually-hidden" for="wall-code">{{ "Code de l'écran" | translate }}</label>
            <input id="wall-code" name="code" class="form-control form-control-lg" autocomplete="off" autocapitalize="characters" spellcheck="false"
              placeholder="ABCD-EFGH" [(ngModel)]="entered" [disabled]="linking()" />
            <button type="submit" class="btn btn-primary btn-lg" [disabled]="linking() || !entered.trim()">{{ 'Relier' | translate }}</button>
          </form>
          @if (problem(); as message) { <p class="kb-wall-problem" role="alert">{{ message }}</p> }
          @if (!installed) {
            <details class="kb-wall-install">
              <summary>{{ "Installer l'écran sur cette tablette (plein écran sans barre)" | translate }}</summary>
              <kiwibi-wall-install [steps]="apple ? 'apple' : 'other'" [address]="home" />
            </details>
          }
        </div>
      }
      @default {
        <header class="kb-wall-head">
          <h1 class="kb-wall-places">{{ places() }}</h1>
        </header>

        <div class="kb-wall-grid">
          @for (tile of tiles(); track tile.key) {
            <div class="kb-wall-cell" [class]="'kb-size-' + tile.size">
              @switch (tile.kind) {
                @case ('clock') {
                  <article class="kb-wall-tile kb-wall-clock" [attr.aria-label]="'Heure' | translate">
                    <div class="kb-wall-time">{{ time() }}</div>
                    <div class="kb-wall-date">{{ date() }}</div>
                  </article>
                }
                @case ('weather') {
                  <article class="kb-wall-tile" [attr.aria-label]="'Météo' | translate">
                    @if (forecast(); as weather) {
                      <div class="kb-wall-weather">
                        <i class="bi" [class]="weather.icon" aria-hidden="true"></i>
                        <span>{{ weather.now }}</span>
                      </div>
                      @if (weather.range) {
                        <div class="kb-wall-metric">{{ weather.range }}</div>
                      }
                    } @else {
                      <div class="kb-wall-metric">{{ 'Météo indisponible' | translate }}</div>
                    }
                  </article>
                }
                @case ('troubles') {
                  <section class="kb-wall-troubles" [attr.aria-label]="'À voir' | translate">
                    @for (trouble of troubles(); track trouble.key) {
                      <div class="kb-wall-trouble" [class.kb-wall-offline]="trouble.offline">
                        <i class="bi" [class]="trouble.offline ? 'bi-wifi-off' : 'bi-exclamation-triangle-fill'" aria-hidden="true"></i>
                        <span class="flex-grow-1">{{ trouble.text }}</span>
                        <small>{{ trouble.when }}</small>
                      </div>
                    } @empty {
                      <div class="kb-wall-tile kb-wall-fine"><i class="bi bi-check-circle-fill" aria-hidden="true"></i>{{ 'Tout va bien' | translate }}</div>
                    }
                  </section>
                }
                @case ('faults') {
                  <section class="kb-wall-troubles" [attr.aria-label]="'Matériel en défaut' | translate">
                    @if (tile.faults.length) { <h2 class="kb-wall-place mb-0">{{ 'Matériel en défaut' | translate }}@if (tile.where) { · {{ tile.where }} }</h2> }
                    @for (fault of tile.faults; track fault.id) {
                      <div class="kb-wall-trouble kb-wall-offline">
                        <i class="bi" [class]="fault.icon" aria-hidden="true"></i>
                        <span class="flex-grow-1">{{ fault.text }}</span>
                        <small>{{ fault.when }}</small>
                      </div>
                    } @empty {
                      <div class="kb-wall-tile kb-wall-fine"><i class="bi bi-check-circle-fill" aria-hidden="true"></i>{{ 'Tout le matériel fonctionne.' | translate }}</div>
                    }
                    @if (tile.more) { <p class="kb-wall-metric mb-0">{{ 'et {{count}} de plus' | translate: { count: tile.more } }}</p> }
                  </section>
                }
                @case ('place') {
                  <section [attr.aria-label]="tile.title">
                    <h2 class="kb-wall-place">{{ tile.title }}</h2>
                    <div class="kb-wall-tiles">
                      @for (device of tile.devices; track device.id) {
                        <ng-container *ngTemplateOutlet="deviceTile; context: { $implicit: device }" />
                      } @empty {
                        <p class="kb-wall-metric">{{ 'Aucun appareil dans ce lieu.' | translate }}</p>
                      }
                    </div>
                  </section>
                }
                @case ('device') {
                  @if (tile.devices[0]; as device) {
                    <ng-container *ngTemplateOutlet="deviceTile; context: { $implicit: device }" />
                  }
                }
                @case ('value') {
                  <article class="kb-wall-tile" [class.kb-wall-dim]="!tile.online">
                    <h3>{{ tile.title }}</h3>
                    <span class="kb-wall-number kb-wall-huge">{{ tile.value ?? '—' }}</span>
                    <span class="kb-wall-metric">{{ tile.metricName }}</span>
                  </article>
                }
                @case ('chart') {
                  <article class="kb-wall-tile">
                    <h3>{{ tile.metricName }} · {{ tile.title }}</h3>
                    <kiwibi-wall-chart [index]="tile.index" [metric]="tile.metric!" [name]="tile.metricName" [words]="words()" [version]="tile.at" />
                  </article>
                }
                @case ('photo') {
                  <article class="kb-wall-tile" [class.kb-wall-passed]="tile.passed">
                    <h3>{{ tile.title }}</h3>
                    @if (tile.passed) {
                      <p class="kb-wall-badge" role="status"><i class="bi bi-person-fill" aria-hidden="true"></i>{{ "Quelqu'un est passé" | translate }}</p>
                    }
                    <kiwibi-wall-photo [index]="tile.index" [name]="tile.title" [at]="tile.photoAt" [live]="tile.live && tile.online" (watch)="watching.set(tile.index)" />
                  </article>
                }
                @case ('scene') {
                  <kiwibi-wall-scene [one]="tile.scene" (said)="say($event)" />
                }
                @case ('mode') {
                  <kiwibi-wall-mode [one]="tile.mode" (said)="say($event)" />
                }
                @case ('button') {
                  @if (tile.button; as button) {
                    <kiwibi-wall-button [one]="button" [catalog]="catalog()" (said)="say($event)" />
                  }
                }
              }
            </div>
          }
        </div>
        @if (watched(); as camera) {
          <kiwibi-wall-live [index]="camera.index" [name]="camera.title" [photoAt]="camera.photoAt" (closed)="unwatch($event)" />
        }
        @if (said(); as message) {
          <p class="kb-wall-said" [class.kb-wall-failed]="message.failed" role="status">{{ message.text }}</p>
        }

        <ng-template #deviceTile let-device>
          <article class="kb-wall-tile" [class.kb-wall-dim]="!device.online">
            <h3>{{ device.name }}</h3>
            @for (value of device.values; track value.metric) {
              <div class="kb-wall-value">
                <span class="kb-wall-number">{{ value.text }}</span>
                <span class="kb-wall-metric">{{ value.name }}</span>
              </div>
            } @empty {
              <div class="kb-wall-metric">{{ device.online ? ('En ligne' | translate) : ('Hors ligne' | translate) }}</div>
            }
          </article>
        </ng-template>

        <footer class="kb-wall-foot">
          @if (lostSince(); as since) {
            <span class="kb-wall-lost"><i class="bi bi-cloud-slash me-1" aria-hidden="true"></i>{{ 'Hors connexion depuis {{when}}' | translate: { when: since } }}</span>
          }
          @if (!awake()) {
            <span>{{ 'Réglez la mise en veille de la tablette sur « Jamais » pour garder cet écran allumé.' | translate }}</span>
          }
          @if (!installed && apple) {
            <span>{{ "Pour un plein écran sans bouton « X », installez l'écran sur l'écran d'accueil (marche à suivre dans Kiwibi, « Relier une tablette »)." | translate }}</span>
          }
          @if (!installed && canFullScreen() && !fullScreen()) {
            <button type="button" class="btn btn-plain ms-auto" (click)="enterFullScreen()">
              <i class="bi bi-arrows-fullscreen me-2" aria-hidden="true"></i>{{ 'Plein écran' | translate }}
            </button>
          }
        </footer>
      }
    }
  `,
})
export class WallPage implements OnInit, OnDestroy {
  private readonly session = inject(Session);
  private readonly document = inject(DOCUMENT);
  private readonly clock = inject(Clock);
  private readonly updates = inject(SwUpdate, { optional: true });
  private readonly code = inject(ActivatedRoute).snapshot.fragment ?? '';

  protected readonly state = signal<'starting' | 'unlinked' | 'ready'>('starting');
  protected readonly problem = signal<string | null>(null);
  protected readonly linking = signal(false);
  protected entered = '';
  /** Installé sur l'écran d'accueil : pas de barre, pas de bouton « Plein écran ». */
  protected readonly installed = installed();
  protected readonly apple = apple();
  protected readonly home = wallHome();
  private manifest: string | null = null;
  private readonly ready = computed(() => this.state() === 'ready');

  private readonly wall = httpResource<WallView>(() => (this.ready() ? '/api/wall' : undefined));
  protected readonly view = latest(this.wall);
  protected readonly catalog = latest(httpResource<CatalogContent>(() =>
    this.ready() ? { url: '/api/catalog', params: { language: language() } } : undefined));
  private readonly weather = httpResource<WallWeather | null>(() => (this.view()?.widgets.some((w) => w.kind === 'weather') ? '/api/wall/weather' : undefined));

  private readonly link = new LiveLink('/api/live', () => this.soon(), {
    accessTokenFactory: async () => (await this.session.token()) ?? '',
  });
  private pending: ReturnType<typeof setTimeout> | undefined;
  private timers: ReturnType<typeof setInterval>[] = [];

  /** Depuis quand l'écran ne joint plus Kiwibi ; null s'il le joint. */
  private readonly lostAt = signal<number | null>(null);
  protected readonly lostSince = computed(() => {
    const lost = this.lostAt();
    return lost === null ? null : new Date(lost).toLocaleTimeString(locale(), { hour: '2-digit', minute: '2-digit' });
  });

  protected readonly awake = signal(true);
  private lock: WakeLockSentinel | null = null;
  protected readonly canFullScreen = signal(!!this.document.fullscreenEnabled);
  protected readonly fullScreen = signal(!!this.document.fullscreenElement);
  private lastGesture = Date.now();
  private theme: string | undefined;

  protected readonly night = computed(() => {
    const view = this.view();
    return !!view && isNight(new Date(this.clock.now()), view.nightFrom, view.nightTo);
  });

  protected readonly time = computed(() =>
    new Date(this.clock.now()).toLocaleTimeString(locale(), { hour: '2-digit', minute: '2-digit' }));
  protected readonly date = computed(() =>
    new Date(this.clock.now()).toLocaleDateString(locale(), { weekday: 'long', day: 'numeric', month: 'long' }));
  protected readonly places = computed(() => this.view()?.places.map((p) => p.name).join(' · ') ?? '');

  protected readonly forecast = computed(() => {
    const weather = this.weather.hasValue() ? this.weather.value() : null;
    if (!weather?.now || weather.now.temperature === null) return null;
    const today = weather.days[0];
    const degrees = (value: number) => `${Math.round(value).toLocaleString(locale())} °C`;
    return {
      icon: weatherIcon(weather.now.code),
      now: degrees(weather.now.temperature),
      range: today?.min != null && today.max != null ? `${degrees(today.min)} / ${degrees(today.max)}` : null,
    };
  });

  /** Les alertes ouvertes, puis les appareils hors ligne. */
  protected readonly troubles = computed(() => {
    const view = this.view();
    if (!view) return [];
    const now = this.clock.now();
    return [
      ...view.alerts.map((a) => ({ key: a.id, offline: false, text: `${a.ruleName} · ${a.deviceName}`, when: ago(a.openedAt, now) })),
      ...view.devices.filter((d) => !d.online).map((d) => ({
        key: d.id, offline: true, text: t('{{name}} est hors ligne', { name: d.name }),
        when: d.lastSeenAt ? t('vu {{when}}', { when: ago(d.lastSeenAt, now) }) : t('jamais vu'),
      })),
    ];
  });

  protected readonly words = computed(() => everyWord(this.catalog()));

  /** Chaque widget, dans l'ordre de l'écran, avec ce qu'il montre. */
  protected readonly tiles = computed(() => {
    const view = this.view();
    if (!view) return [];
    const words = this.words();
    const devices = new Map(view.devices.map((d) => [d.id, d]));
    const tile = (device: WallDevice) => ({
      id: device.id, name: device.name, online: device.online,
      values: device.values.map((v) => ({ metric: v.metric, name: words.name(v.metric), text: words.measure(v) })),
    });
    return view.widgets.map((widget) => {
      const device = widget.deviceId ? devices.get(widget.deviceId) : undefined;
      const measured = device?.values.find((v) => v.metric === widget.metric);
      const shown = widget.kind === 'place' ? view.devices.filter((d) => d.placeId === widget.placeId)
        // Ceux qui mesurent d'abord.
        .sort((a, b) => Number(!a.values.length) - Number(!b.values.length)) : device ? [device] : [];
      return {
        key: `${widget.index}-${widget.kind}`, index: widget.index, kind: widget.kind, size: widget.size, metric: widget.metric,
        title: widget.kind === 'place' ? view.places.find((p) => p.id === widget.placeId)?.name ?? '' : device?.name ?? '',
        online: device?.online ?? true,
        devices: shown.map(tile),
        where: widget.kind === 'faults' ? view.places.find((p) => p.id === widget.placeId)?.name ?? '' : '',
        faults: (widget.faults?.first ?? []).map((f) => ({
          id: f.id, icon: faultIcon(f.kind), text: `${faultName(f)} · ${f.devices[0].what}`, when: ago(f.since, this.clock.now()),
        })),
        more: widget.faults ? widget.faults.count - widget.faults.first.length : 0,
        metricName: widget.metric ? words.name(widget.metric) : '',
        value: measured ? words.measure(measured) : null,
        at: measured?.at ?? null,
        photoAt: widget.photoAt,
        live: widget.live,
        passed: (this.passed()[widget.index]?.until ?? 0) > this.clock.now(),
        button: widget.kind === 'button' ? view.buttons.find((b) => b.index === widget.index) ?? null : null,
        scene: widget.kind === 'scene' ? view.scenes.find((s) => s.index === widget.index) ?? null : null,
        mode: widget.kind === 'mode' ? view.modes.find((m) => m.index === widget.index) ?? null : null,
      };
    });
  });

  /** Qui vient de passer, par rang de widget. Compté à partir de l'annonce : l'heure de la tablette peut être fausse. */
  private readonly passed = signal<Record<number, { at: string; until: number }>>({});

  /** Le rang de la caméra regardée en direct. */
  protected readonly watching = signal<number | null>(null);
  protected readonly watched = computed(() => {
    const index = this.watching();
    return index === null ? null : this.tiles().find((tile) => tile.index === index && tile.live) ?? null;
  });

  protected unwatch(problem: string | null): void {
    this.watching.set(null);
    if (problem) this.say({ text: problem, failed: true });
  }

  /** Ce qu'un bouton vient de dire, quelques secondes. */
  protected readonly said = signal<WallSaid | null>(null);
  private hide: ReturnType<typeof setTimeout> | undefined;

  protected say(message: WallSaid): void {
    clearTimeout(this.hide);
    this.said.set(message);
    this.hide = setTimeout(() => this.said.set(null), 6000);
    // Même en échec : une ambiance peut avoir réglé une partie des appareils.
    this.soon();
  }

  constructor() {
    // Une réponse : l'écran joint Kiwibi. Une erreur : refus (plus relié) ou coupure (on garde ce qui est affiché).
    effect(() => {
      const error = this.wall.error();
      if (this.wall.hasValue() && !error) untracked(() => this.lostAt.set(null));
      if (!error) return;
      untracked(() => {
        if (error instanceof HttpErrorResponse && (error.status === 401 || error.status === 403)) {
          this.state.set('unlinked');
          this.session.forget();
          this.problem.set(t("Cet écran a été délié ou supprimé dans Kiwibi. Affichez un nouveau code pour le relier."));
          void this.link.close();
        } else this.lostAt.update((lost) => lost ?? Date.now());
      });
    });
    effect(() => {
      this.link.starts(); // reprise après une coupure : des changements ont pu être manqués
      untracked(() => this.ready() && this.wall.reload());
    });
    effect(() => {
      const widgets = this.view()?.widgets ?? [];
      untracked(() => this.passed.update((before) => Object.fromEntries(widgets.filter((w) => w.passedAt).map((w) =>
        [w.index, before[w.index]?.at === w.passedAt ? before[w.index] : { at: w.passedAt!, until: Date.now() + JUST_PASSED }]))));
    });
    // L'accord vient d'être retiré, ou le direct éteint : l'écran se referme sans attendre la coupure de la vidéo.
    effect(() => {
      if (this.watching() !== null && !this.watched()) untracked(() => this.unwatch(t('Le direct a été arrêté.')));
    });
    // Nuit : thème sombre en plus de la luminosité réduite.
    effect(() => {
      const night = this.night();
      untracked(() => {
        const root = this.document.documentElement;
        this.theme ??= root.dataset['bsTheme'];
        root.dataset['bsTheme'] = night ? 'dark' : (this.theme ?? 'light');
      });
    });
  }

  async ngOnInit(): Promise<void> {
    this.useWallManifest();
    // Le code ne reste pas dans l'historique du navigateur.
    if (this.code) history.replaceState(null, '', location.pathname);
    await this.connect(this.code);
  }

  /** Le code tapé sur la tablette : utile sur iPad, où l'écran installé ne reçoit pas la liaison faite dans Safari. */
  protected async typed(): Promise<void> {
    this.linking.set(true);
    try {
      await this.connect(this.entered.trim());
    } finally {
      this.linking.set(false);
    }
  }

  /**
   * Installé, l'écran doit s'ouvrir sur « /wall », et à part de Kiwibi : la page annonce son propre manifeste au
   * navigateur, qui le lit au moment d'« Ajouter à l'écran d'accueil ».
   */
  private useWallManifest(): void {
    const link = this.document.querySelector<HTMLLinkElement>('link[rel="manifest"]');
    if (link) {
      this.manifest = link.getAttribute('href');
      link.setAttribute('href', 'manifest-wall.webmanifest');
    }
    this.document.querySelector('meta[name="apple-mobile-web-app-title"]')?.setAttribute('content', t('Écran mural'));
  }

  private async connect(code: string): Promise<void> {
    try {
      if (code) await this.session.enterWall(code);
      if (!(await this.session.token())) {
        this.session.forget();
        return this.state.set('unlinked');
      }
    } catch (error) {
      this.session.forget();
      this.problem.set(errorMessage(error));
      return this.state.set('unlinked');
    }
    this.problem.set(null);
    this.state.set('ready');
    void this.link.open();
    this.timers.push(
      setInterval(() => this.wall.reload(), SAFETY_RELOAD),
      setInterval(() => this.weather.reload(), WEATHER_RELOAD),
    );
    this.watchUpdates();
    void this.keepAwake();
    this.document.addEventListener('visibilitychange', this.onVisible);
    this.document.addEventListener('fullscreenchange', this.onFullScreen);
    this.document.addEventListener('pointerdown', this.onGesture);
  }

  ngOnDestroy(): void {
    clearTimeout(this.pending);
    clearTimeout(this.hide);
    this.timers.forEach(clearInterval);
    void this.link.close();
    void this.lock?.release().catch(() => undefined);
    this.document.removeEventListener('visibilitychange', this.onVisible);
    this.document.removeEventListener('fullscreenchange', this.onFullScreen);
    this.document.removeEventListener('pointerdown', this.onGesture);
    if (this.theme !== undefined) this.document.documentElement.dataset['bsTheme'] = this.theme;
    if (this.manifest !== null) this.document.querySelector('link[rel="manifest"]')?.setAttribute('href', this.manifest);
    this.document.querySelector('meta[name="apple-mobile-web-app-title"]')?.setAttribute('content', 'Kiwibi');
  }

  protected enterFullScreen(): void {
    void this.document.documentElement.requestFullscreen().catch(() => this.canFullScreen.set(false));
  }

  /** Les mesures affluent : une relecture par seconde au plus. */
  protected soon(): void {
    this.pending ??= setTimeout(() => {
      this.pending = undefined;
      this.wall.reload();
    }, 1000);
  }

  /** Le navigateur relâche la demande quand la page est cachée : elle est refaite au retour. */
  private async keepAwake(): Promise<void> {
    if (!('wakeLock' in navigator)) return this.awake.set(false);
    try {
      this.lock = await navigator.wakeLock.request('screen');
      this.awake.set(true);
    } catch {
      this.awake.set(false);
    }
  }

  private readonly onVisible = () => {
    if (this.document.visibilityState !== 'visible') return;
    void this.keepAwake();
    this.wall.reload();
  };

  private readonly onFullScreen = () => this.fullScreen.set(!!this.document.fullscreenElement);

  private readonly onGesture = () => (this.lastGesture = Date.now());

  /** Une nouvelle version est prête : elle est chargée la nuit, ou après une minute sans geste. */
  private watchUpdates(): void {
    const updates = this.updates;
    if (!updates?.isEnabled) return;
    updates.versionUpdates.pipe(filter((e) => e.type === 'VERSION_READY'), first()).subscribe(() => {
      this.timers.push(setInterval(() => {
        if (this.watching() !== null) return;
        if (this.night() || Date.now() - this.lastGesture > IDLE_BEFORE_UPDATE) this.document.location.reload();
      }, 10_000));
    });
    this.timers.push(setInterval(() => void updates.checkForUpdate().catch(() => false), 30 * 60_000));
  }
}
