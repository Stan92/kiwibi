import { httpResource } from '@angular/common/http';
import { Component, computed, inject, input } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { Clock } from '../../core/clock';
import { weekDays } from '../../core/catalog';
import { latest } from '../../core/latest';
import { Device } from '../../core/models';
import { refreshOnChange, reloader } from '../../core/refresh';
import { Session } from '../../core/session';
import { Surveillance, pauseBands, surveillanceReason, surveillanceState } from '../../core/surveillance';
import { Dialogs } from '../../shared/dialogs';

/** Une caméra : surveille-t-elle en ce moment, jusqu'à quand, et pourquoi. Rien pour un autre appareil. */
@Component({
  selector: 'kiwibi-surveillance',
  imports: [TranslatePipe],
  template: `
    @if (rule(); as one) {
      <section class="card" [attr.aria-label]="'Surveillance' | translate">
        <div class="card-body kb-watch" [class.paused]="one.pausedSince">
          <i class="bi" [class]="one.pausedSince ? 'bi-pause-circle' : 'bi-eye'" aria-hidden="true"></i>
          <div class="kb-shrink" role="status">
            <span class="d-block small text-secondary">{{ 'Surveillance' | translate }}</span>
            <strong class="d-block">{{ state() }}</strong>
            <span class="small text-secondary">{{ reason() }}</span>
          </div>
          @if (session.canManage()) {
            <button type="button" class="btn btn-plain" [attr.aria-label]="'Régler la surveillance' | translate" (click)="settle(one)">
              <i class="bi bi-sliders me-2" aria-hidden="true"></i>{{ 'Régler' | translate }}
            </button>
          }
        </div>
        @if (one.rest === 'hours') {
          <details class="kb-week">
            <summary>{{ 'Ses heures de pause, sur la semaine' | translate }}</summary>
            <div class="kb-week-grid" aria-hidden="true">
              @for (day of week(); track $index) {
                <span>{{ weekDays[$index] | translate }}</span>
                <div>@for (band of day; track band.left) { <i [style.left.%]="band.left" [style.width.%]="band.width"></i> }</div>
              }
              <span></span><div class="hours"><span>0 h</span><span>6 h</span><span>12 h</span><span>18 h</span><span>24 h</span></div>
            </div>
          </details>
        }
      </section>
    }
  `,
})
export class SurveillanceCard {
  readonly device = input.required<Device>();

  private readonly clock = inject(Clock);
  private readonly dialogs = inject(Dialogs);
  protected readonly session = inject(Session);
  protected readonly weekDays = weekDays;

  private readonly id = computed(() => this.device().id);
  private readonly resource = httpResource<Surveillance | null>(() => `/api/devices/${encodeURIComponent(this.id())}/surveillance`);
  protected readonly rule = latest(this.resource, this.id);
  private readonly reload = reloader(this.resource);
  protected readonly state = computed(() => surveillanceState(this.rule()!, new Date(this.clock.now())));
  protected readonly reason = computed(() => surveillanceReason(this.rule()!));
  protected readonly week = computed(() => pauseBands(this.rule()!.hours));

  constructor() {
    refreshOnChange(() => this.reload());
  }

  protected async settle(rule: Surveillance): Promise<void> {
    const { SurveillanceDialog } = await import('./surveillance-dialog');
    if ((await this.dialogs.open(SurveillanceDialog, { device: this.device(), rule })).done) this.reload();
  }
}
