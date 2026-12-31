import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, input, output, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { Clock } from '../../core/clock';
import { errorMessage } from '../../core/errors';
import { waitingText } from '../../core/scenario-runs';
import { Automations, Names } from '../../core/scenarios';
import { Session } from '../../core/session';
import { Toasts } from '../../core/toasts';
import { t } from '../../core/translation';

/** « En ce moment » : les scénarios partis qui attendent de faire la suite, avec « Arrêter ». Rien s'il n'y en a pas. */
@Component({
  selector: 'kiwibi-waiting-list',
  imports: [TranslatePipe],
  template: `
    @if (rows().length) {
      <section class="card mb-0" aria-labelledby="waiting-title">
        <div class="card-header kb-head"><h2 class="h3 mb-0" id="waiting-title">{{ 'En ce moment' | translate }}</h2></div>
        <ul class="kb-rows">
          @for (row of rows(); track row.id) {
            <li [attr.aria-label]="row.name">
              <i class="bi kb-step" [class]="row.asking ? 'tell bi-question-circle' : 'if bi-hourglass-split'" aria-hidden="true"></i>
              <div class="what"><strong class="text-break">{{ row.name }}</strong><div class="small text-break">{{ row.text }}</div></div>
              @if (session.canManage()) {
                <button type="button" class="btn btn-plain" [disabled]="busy()" [attr.aria-label]="'Arrêter {{name}}' | translate: { name: row.name }" (click)="stop(row.id)">{{ 'Arrêter' | translate }}</button>
              }
            </li>
          }
        </ul>
      </section>
    }
  `,
  host: { '[hidden]': '!rows().length' },
})
export class WaitingList {
  readonly all = input.required<Automations | null>();
  readonly names = input.required<Names>();
  readonly changed = output();

  private readonly http = inject(HttpClient);
  private readonly clock = inject(Clock);
  private readonly toasts = inject(Toasts);
  protected readonly session = inject(Session);
  protected readonly busy = signal(false);
  protected readonly rows = computed(() => (this.all()?.waiting ?? []).map((one) => ({
    id: one.id, name: one.name, asking: one.asking, text: waitingText(one, this.all()!.scenarios, this.names(), this.clock.now()),
  })));

  protected async stop(id: string): Promise<void> {
    this.busy.set(true);
    try {
      await firstValueFrom(this.http.post(`/api/scenarios/runs/${id}/stop`, null));
      this.toasts.success(t('Arrêté : la suite ne partira pas.'));
    } catch (error) {
      this.toasts.failure(errorMessage(error));
    } finally {
      this.busy.set(false);
      this.changed.emit();
    }
  }
}
