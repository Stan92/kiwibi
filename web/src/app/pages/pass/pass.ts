import { HttpErrorResponse, httpResource } from '@angular/common/http';
import { Component, OnDestroy, computed, effect, inject, signal } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { CatalogContent, deviceWords } from '../../core/catalog';
import { Clock } from '../../core/clock';
import { errorMessage } from '../../core/errors';
import { ago } from '../../core/format';
import { latest } from '../../core/latest';
import { language } from '../../core/locale';
import { GuestPage, hoursText, longMoment } from '../../core/passes';
import { reloader } from '../../core/refresh';
import { Session } from '../../core/session';
import { t } from '../../core/translation';
import { LanguagePicker } from '../../shared/language-picker';
import { Logo } from '../../shared/logo';
import { Wordmark } from '../../shared/wordmark';
import { AuthCard } from '../auth/auth-card';
import { WallButton, WallSaid } from '../wall/wall-button';
import { WallScene } from '../wall/wall-scene';

/** Pas de liaison en direct pour un invité : elle dirait ce qui se passe dans la maison. La page se relit. */
const RELOAD = 15_000;
/** Après une commande, la carte répond le plus souvent dans ces temps-là. */
const AFTER_PRESS = [1_500, 4_000, 8_000];
/** Le dernier lien ouvert ici : il a servi, et ne vaut plus rien ailleurs. */
const OPENED = 'kiwibi-pass';

/**
 * La page d'un invité de passage : ses boutons, ses mesures, et rien d'autre. Ouvrir l'adresse ne suffit pas à prendre
 * l'accès, car les messageries lisent les liens pour en montrer un aperçu : il faut toucher « Ouvrir ».
 */
@Component({
  selector: 'kiwibi-pass-page',
  imports: [AuthCard, LanguagePicker, Logo, TranslatePipe, WallButton, WallScene, Wordmark],
  template: `
    @switch (state()) {
      @case ('invited') {
        <kiwibi-auth-card [heading]="'On vous confie un accès' | translate" [error]="problem()">
          <p>{{ "Quelques commandes de la maison de quelqu'un, pour quelques jours. Rien à installer, pas de compte à créer." | translate }}</p>
          <p class="kb-pass-note"><i class="bi bi-phone" aria-hidden="true"></i><span>{{ "Ouvrez-le sur le téléphone dont vous vous servirez : ce lien ne marche que sur un seul." | translate }}</span></p>
          @if (session.signedIn()) {
            <p class="kb-alert"><i class="bi bi-exclamation-triangle" aria-hidden="true"></i>{{ 'Vous êtes connecté à votre propre compte Kiwibi ici : ouvrir cet accès vous en déconnectera.' | translate }}</p>
          }
          <button type="button" class="btn btn-primary btn-lg w-100" [disabled]="opening()" (click)="open()">{{ 'Ouvrir' | translate }}</button>
        </kiwibi-auth-card>
      }
      @case ('over') {
        <kiwibi-auth-card [heading]="'Accès terminé' | translate">
          <p class="mb-0">{{ "Cet accès n'est plus ouvert sur ce téléphone. S'il vous en faut un autre, demandez un nouveau lien à la personne qui vous l'avait donné." | translate }}</p>
        </kiwibi-auth-card>
      }
      @default {
        <header class="kb-pass-top"><kiwibi-logo [size]="32" /><kiwibi-wordmark /><kiwibi-language-picker /></header>
        <main class="kb-pass-main">
          @if (view(); as page) {
            <div>
              <h1 class="h2 mb-1">{{ 'Bonjour' | translate }}</h1>
              <p class="text-secondary mb-0">{{ where() }}</p>
            </div>
            @if (lost()) {
              <p class="kb-alert mb-0" role="alert"><i class="bi bi-cloud-slash" aria-hidden="true"></i>{{ 'Kiwibi ne répond pas pour le moment. Nouvel essai dans quelques secondes.' | translate }}</p>
            }
            @if (waiting(); as when) {
              <p class="kb-pass-note mb-0" role="status"><i class="bi bi-clock" aria-hidden="true"></i><span>{{ when }}</span></p>
            } @else {
              <div class="kb-pass-tiles">
                @for (tile of tiles(); track tile.index) {
                  @if (tile.button; as button) {
                    <kiwibi-wall-button base="/api/pass/buttons" [one]="button" [catalog]="catalog()" (said)="say($event)" />
                  } @else if (tile.scene; as scene) {
                    <kiwibi-wall-scene base="/api/pass/widgets" [one]="scene" (said)="say($event)" />
                  } @else if (tile.value; as value) {
                    <article class="kb-wall-tile" [class.kb-wall-dim]="!value.online">
                      <h3>{{ value.name }}</h3>
                      <span class="kb-wall-number">{{ value.text }}</span>
                      <span class="kb-wall-metric">{{ value.when }}</span>
                    </article>
                  }
                } @empty {
                  <p class="text-secondary mb-0">{{ "Ce qui vous était confié n'existe plus. Prévenez la personne qui vous a donné l'accès." | translate }}</p>
                }
              </div>
              @if (said(); as message) { <p class="kb-pass-said mb-0" [class.failed]="message.failed" role="status">{{ message.text }}</p> }
            }
            <p class="kb-pass-note mb-0"><i class="bi bi-info-circle" aria-hidden="true"></i><span>{{ limits() }}</span></p>
            <p class="small text-secondary text-center mb-0">{{ 'Ce que vous faites ici est noté.' | translate }}</p>
          } @else if (lost()) {
            <p class="kb-alert mb-0" role="alert"><i class="bi bi-cloud-slash" aria-hidden="true"></i>{{ 'Kiwibi ne répond pas pour le moment. Nouvel essai dans quelques secondes.' | translate }}</p>
          } @else {
            <p class="text-secondary">{{ 'Chargement…' | translate }}</p>
          }
        </main>
      }
    }
  `,
})
export class PassPage implements OnDestroy {
  protected readonly session = inject(Session);
  private readonly clock = inject(Clock);
  private readonly code = inject(ActivatedRoute).snapshot.fragment ?? '';

  protected readonly state = signal<'invited' | 'open' | 'over'>(
    // Un lien que ce téléphone n'a jamais ouvert ; sinon, l'accès y est déjà, ou il est fini.
    this.code && localStorage.getItem(OPENED) !== this.code ? 'invited' : this.session.pass() ? 'open' : 'over');
  protected readonly problem = signal<string | null>(null);
  protected readonly opening = signal(false);
  protected readonly said = signal<WallSaid | null>(null);

  private readonly page = httpResource<GuestPage>(() => (this.state() === 'open' ? '/api/pass' : undefined));
  protected readonly view = latest(this.page);
  protected readonly catalog = latest(httpResource<CatalogContent>(() =>
    this.view()?.phase === 'open' ? { url: '/api/pass/catalog', params: { language: language() } } : undefined));
  protected readonly lost = computed(() => !!this.page.error() && !this.refused());
  private readonly refused = computed(() => {
    const error = this.page.error();
    // La réponse d'une ressource en échec est enveloppée ou non, selon ce qui a échoué.
    return error instanceof HttpErrorResponse && [401, 403, 404].includes(error.status);
  });

  private readonly reload = reloader(this.page);
  private readonly timer = setInterval(() => document.visibilityState === 'visible' && this.state() === 'open' && this.reload(), RELOAD);
  private soon: ReturnType<typeof setTimeout>[] = [];
  private readonly shown = () => document.visibilityState === 'visible' && this.state() === 'open' && this.reload();

  protected readonly where = computed(() => {
    const page = this.view()!;
    const host = page.host ? t('Chez {{name}}', { name: page.host }) : '';
    return [host, page.placeName].filter(Boolean).join(' · ');
  });

  /** Pas encore commencé, ou hors de ses heures : quand revenir. */
  protected readonly waiting = computed(() => {
    const page = this.view()!;
    const hours = hoursText(page.hourFrom, page.hourTo);
    if (page.phase === 'upcoming') return t('Votre accès commence {{when}}.', { when: longMoment(page.startsAt) });
    return page.phase === 'closed' ? t('Votre accès est ouvert {{hours}}. Revenez à ces heures-là.', { hours }) : null;
  });

  protected readonly limits = computed(() => {
    const page = this.view()!;
    const when = longMoment(page.endsAt);
    return page.host ? t("Vous ne voyez que ce que {{name}} vous a confié. Accès jusqu'au {{when}}.", { name: page.host, when })
      : t("Vous ne voyez que ce qui vous a été confié. Accès jusqu'au {{when}}.", { when });
  });

  /** Dans l'ordre où tout a été confié. */
  protected readonly tiles = computed(() => {
    const page = this.view()!;
    const now = this.clock.now();
    return [
      ...page.buttons.map((button) => ({ index: button.index, button, scene: null, value: null })),
      ...page.scenes.map((scene) => ({ index: scene.index, button: null, scene, value: null })),
      ...page.values.map((v) => {
        const words = deviceWords(this.catalog(), v.deviceId);
        return { index: v.index, button: null, scene: null, value: {
          online: v.online, name: t('{{device}} : {{what}}', { device: v.deviceName, what: words.name(v.metric) }),
          text: v.value === null || !v.at ? '—' : words.measure({ metric: v.metric, value: v.value }), when: v.at ? ago(v.at, now) : t('Pas encore de mesure'),
        } };
      }),
    ].sort((a, b) => a.index - b.index);
  });

  constructor() {
    // Retiré ou terminé pendant qu'il était ouvert.
    effect(() => { if (this.refused()) this.state.set('over'); });
    document.addEventListener('visibilitychange', this.shown);
  }

  ngOnDestroy(): void {
    clearInterval(this.timer);
    this.soon.forEach(clearTimeout);
    document.removeEventListener('visibilitychange', this.shown);
  }

  protected async open(): Promise<void> {
    this.opening.set(true);
    this.problem.set(null);
    try {
      await this.session.enterPass(this.code);
      localStorage.setItem(OPENED, this.code);
      this.state.set('open');
    } catch (error) {
      this.problem.set(errorMessage(error));
    } finally {
      this.opening.set(false);
    }
  }

  protected say(message: WallSaid): void {
    this.said.set(message);
    this.soon.forEach(clearTimeout);
    this.soon = AFTER_PRESS.map((delay) => setTimeout(() => this.reload(), delay));
  }
}
