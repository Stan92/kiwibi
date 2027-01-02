import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, input, output, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { alertSubject, alertText, outageCause, outageTitle } from '../../core/alerts';
import { leftText } from '../../core/battery';
import { Catalog } from '../../core/catalog';
import { Clock } from '../../core/clock';
import { errorMessage } from '../../core/errors';
import { ago } from '../../core/format';
import { Home } from '../../core/home';
import { Rooms } from '../../core/rooms';
import { Session } from '../../core/session';
import { Toasts } from '../../core/toasts';
import { t } from '../../core/translation';

/** Une ligne à regarder. « away » : l'appareil muet que l'on peut dire éteint exprès. */
interface Line {
  key: string;
  title: string;
  detail: string;
  link: string[];
  params?: Record<string, string>;
  open: string;
  away?: string;
}

/** Au-delà, « Voir tout » déplie le reste. */
const shown = 5;

/** « Tout va bien », « Rien d'urgent » (une panne récente), ou « 2 choses à regarder », chacune avec son bouton. */
@Component({
  selector: 'kiwibi-watch',
  imports: [RouterLink, TranslatePipe],
  template: `
    @if (lines().length) {
      <section class="card kb-state-card watch" aria-labelledby="watch-title">
        <div class="kb-state-head">
          <i class="bi bi-exclamation-circle" aria-hidden="true"></i>
          <h2 class="h3 mb-0" id="watch-title">
            {{ lines().length === 1 ? ('1 chose à regarder' | translate) : ('{{count}} choses à regarder' | translate: { count: lines().length }) }}
          </h2>
        </div>
        <ul>
          @for (line of visible(); track line.key) {
            <li>
              <div class="kb-shrink">
                <strong class="d-block text-break">{{ line.title }}</strong>
                <span class="small text-secondary text-break">{{ line.detail }}</span>
              </div>
              <div class="d-flex flex-wrap gap-2">
                <a class="btn btn-plain" [routerLink]="line.link" [queryParams]="line.params" [attr.aria-label]="labels.about(line.open, line.title)">{{ line.open }}</a>
                @if (line.away && session.canManage()) {
                  <button
                    type="button" class="btn btn-plain" [disabled]="busy()" [title]="'Éteint exprès : l\\'accueil n\\'en parle plus jusqu\\'à son retour. Vos alertes continuent.' | translate"
                    [attr.aria-label]="labels.about(labels.intended(), line.title)" (click)="expect(line.away)"
                  >{{ labels.intended() }}</button>
                }
              </div>
            </li>
          }
        </ul>
        @if (lines().length > visible().length) {
          <button type="button" class="btn btn-link" (click)="all.set(true)">{{ 'Voir tout' | translate }}</button>
        }
      </section>
    } @else if (home().expected) {
      <section class="card kb-state-card" [class.calm]="home().faults.count" aria-labelledby="watch-title">
        <div class="kb-state-head">
          @if (home().faults.count; as faults) {
            <!-- Rien ne demande d'agir, mais tout ne marche pas : le dire sans inquiéter. -->
            <i class="bi bi-info-circle" aria-hidden="true"></i>
            <div>
              <h2 class="h3 mb-0" id="watch-title">{{ "Rien d'urgent" | translate }}</h2>
              <span class="small text-secondary">{{ quiet() }}</span>
              <a class="small d-block" routerLink="/problems">{{ faults === 1 ? ('1 panne en cours' | translate) : ('{{count}} pannes en cours' | translate: { count: faults }) }}</a>
            </div>
          } @else {
            <i class="bi bi-check-circle" aria-hidden="true"></i>
            <div>
              <h2 class="h3 mb-0" id="watch-title">{{ 'Tout va bien' | translate }}</h2>
              <span class="small text-secondary">{{ quiet() }}</span>
            </div>
          }
        </div>
      </section>
    }
  `,
})
export class WatchCard {
  private readonly http = inject(HttpClient);
  private readonly catalog = inject(Catalog);
  private readonly clock = inject(Clock);
  private readonly rooms = inject(Rooms);
  private readonly toasts = inject(Toasts);
  protected readonly session = inject(Session);

  readonly home = input.required<Home>();
  /** Un appareil a été dit éteint exprès : l'accueil est à relire. */
  readonly changed = output<void>();

  protected readonly all = signal(false);
  protected readonly busy = signal(false);
  protected readonly labels = {
    about: (what: string, name: string) => t('{{name}} : {{value}}', { name, value: what }),
    intended: () => t("C'est voulu"),
  };

  protected readonly lines = computed((): Line[] => {
    const { alerts, offline, batteries, scenarios } = this.home().watch;
    const [now, see] = [this.clock.now(), t('Voir')];
    return [
      ...alerts.filter((a) => a.outage).map((a) => ({
        key: a.id, title: outageTitle(a.outage!, a.placeName), detail: [outageCause(a.outage!), ago(a.outage!.since, now)].filter(Boolean).join(' · '),
        link: ['/alerts'], open: see,
      })),
      ...alerts.filter((a) => !a.outage).map((a) => ({
        key: a.id, title: `${alertSubject(a)} · ${alertText(a, this.catalog.of(a.deviceId))}`, detail: a.kind === 'silence' ? ago(a.since, now) : `${a.placeName} · ${ago(a.since, now)}`,
        link: ['/devices', a.deviceId], params: { tab: 'alerts' }, open: see,
      })),
      ...offline.map((d) => ({
        key: d.id, title: t('« {{name}} » ne répond plus', { name: d.name }), detail: `${this.rooms.where(d)} · ${ago(d.lastSeenAt, now)}`,
        link: ['/devices', d.id], open: t('Pourquoi ?'), away: d.id,
      })),
      ...batteries.map((b) => ({
        key: `${b.deviceId}/${b.name}`, title: b.hours === null || b.hours === undefined ? t('Batterie faible : {{name}}', { name: b.name })
          : b.hours ? t('{{name}} : batterie vide dans {{left}}', { name: b.name, left: leftText(b.hours) }) : t('{{name}} : batterie presque vide', { name: b.name }),
        detail: `${this.catalog.all().measure({ metric: 'battery', value: b.percent })} · ${this.rooms.where(b)}`,
        link: ['/devices', b.deviceId], params: { tab: 'measures', metric: 'battery' }, open: see,
      })),
      ...scenarios.map((s) => ({
        key: s.id, title: t('Kiwibi a suspendu le scénario « {{name}} »', { name: s.name }), detail: s.reason, link: ['/automations'], open: see,
      })),
    ];
  });
  protected readonly visible = computed(() => (this.all() ? this.lines() : this.lines().slice(0, shown)));

  protected readonly quiet = computed(() => {
    const { expected, answering } = this.home();
    if (answering < expected) return t('{{count}} sur {{total}} appareils répondent. Aucune alerte.', { count: answering, total: expected });
    return expected === 1 ? t('Votre appareil répond. Aucune alerte.') : t('{{count}} appareils répondent. Aucune alerte.', { count: expected });
  });

  protected async expect(device: string): Promise<void> {
    this.busy.set(true);
    try {
      await firstValueFrom(this.http.post(`/api/devices/${encodeURIComponent(device)}/expected-offline`, null));
      this.changed.emit();
    } catch (error) {
      this.toasts.failure(errorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }
}
