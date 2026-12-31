import { HttpClient, httpResource } from '@angular/common/http';
import { Component, computed, inject, input, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { Clock } from '../core/clock';
import { errorMessage } from '../core/errors';
import { latest } from '../core/latest';
import { locale } from '../core/locale';
import { Park } from '../core/park';
import { Pause, PauseGroup, groupPauses, pauseText } from '../core/pauses';
import { refreshOnChange, reloader } from '../core/refresh';
import { Session } from '../core/session';
import { Toasts } from '../core/toasts';
import { t } from '../core/translation';

/** « En pause jusqu'à demain, 07:00 », avec « Reprendre maintenant ». Rien tant que rien n'est en pause ; il disparaît seul à la fin. */
@Component({
  selector: 'kiwibi-pause-band',
  host: { class: 'kb-pauses' },
  imports: [TranslatePipe],
  template: `
    @for (row of rows(); track row.group.until + row.group.by) {
      <section class="kb-alert kb-pause" [attr.aria-label]="'Automatismes en pause' | translate">
        <i class="bi bi-pause-circle" aria-hidden="true"></i>
        <div class="kb-shrink flex-grow-1">
          <strong class="d-block">{{ row.title }}</strong>
          <span class="small text-break">{{ row.detail }}</span>
        </div>
        @if (session.canManage()) {
          <button type="button" class="btn btn-primary" [disabled]="busy()" (click)="resume(row.group)">{{ 'Reprendre maintenant' | translate }}</button>
        }
      </section>
    }
  `,
})
export class PauseBand {
  /** Ne montrer que ce lieu, celui d'un appareil ; sans lui, tous. */
  readonly place = input<string>();

  private readonly http = inject(HttpClient);
  private readonly clock = inject(Clock);
  private readonly park = inject(Park);
  private readonly toasts = inject(Toasts);
  protected readonly session = inject(Session);
  protected readonly busy = signal(false);

  private readonly resource = httpResource<Pause[]>(() => '/api/pauses');
  private readonly all = latest(this.resource);
  private readonly current = computed(() => (this.all() ?? []).filter((p) => Date.parse(p.until) > this.clock.now()),
    { equal: (a, b) => a.length === b.length && a.every((one, i) => one === b[i]) });
  /** Les lieux en pause en ce moment. */
  readonly places = computed(() => new Set(this.current().map((p) => p.placeId)));
  readonly reload = reloader(this.resource);

  protected readonly rows = computed(() => groupPauses(this.current().filter((p) => !this.place() || p.placeId === this.place())).map((group) => {
    const names = group.places.map((p) => p.name);
    return {
      group, title: pauseText(new Date(group.until), new Date()),
      detail: [
        // Un seul lieu, ou tous : rien à préciser.
        names.length < (this.park.places()?.length ?? 0) ? t('Pour {{places}}.', { places: new Intl.ListFormat(locale()).format(names) }) : '',
        group.by ? t('Demandé par {{name}}.', { name: group.by }) : '',
        t('Les alertes continuent.'),
      ].filter(Boolean).join(' '),
    };
  }));

  constructor() {
    refreshOnChange(this.reload, 1000);
  }

  protected async resume({ places }: PauseGroup): Promise<void> {
    this.busy.set(true);
    try {
      for (const { id } of places) await firstValueFrom(this.http.put('/api/pauses', { placeId: id, until: null }));
      this.toasts.success(t('Les automatismes ont repris.'));
    } catch (error) {
      this.toasts.failure(errorMessage(error));
    } finally {
      this.busy.set(false);
      this.reload();
    }
  }
}
