import { Component, computed, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { Clock } from '../../../core/clock';
import { FaultSummary, faultIcon, faultName } from '../../../core/faults';
import { ago } from '../../../core/format';

/** « Matériel en défaut » : combien, et les trois premiers. */
@Component({
  selector: 'kiwibi-faults-widget',
  imports: [RouterLink, TranslatePipe],
  template: `
    <div class="kb-tile-head"><i class="bi bi-tools" aria-hidden="true"></i><strong class="flex-grow-1">{{ 'Matériel en défaut' | translate }}</strong>
      @if (summary()?.count) { <span class="kb-fault-count">{{ summary()!.count }}</span> }
    </div>
    @if (rows().length) {
      <ul class="kb-fault-rows">
        @for (row of rows(); track row.id) {
          <li><i class="bi" [class]="row.icon" aria-hidden="true"></i><span><b>{{ row.name }}</b> {{ row.what }}</span><small>{{ row.when }}</small></li>
        }
      </ul>
    } @else if (summary()) {
      <p class="kb-fault-fine"><i class="bi bi-check-circle-fill" aria-hidden="true"></i>{{ 'Tout le matériel fonctionne.' | translate }}</p>
    }
    <div class="kb-tile-foot"><a routerLink="/problems">{{ 'Journal des pannes' | translate }}</a></div>
  `,
})
export class FaultsWidget {
  private readonly clock = inject(Clock);
  /** Null tant que rien n'est arrivé. */
  readonly summary = input.required<FaultSummary | null>();
  protected readonly rows = computed(() => (this.summary()?.first ?? []).map((fault) => ({
    id: fault.id, name: faultName(fault), what: fault.devices[0].what, icon: faultIcon(fault.kind), when: ago(fault.since, this.clock.now()),
  })));
}
