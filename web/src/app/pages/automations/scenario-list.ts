import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { errorMessage } from '../../core/errors';
import { localPages } from '../../core/local-pages';
import { lastText } from '../../core/scenario-runs';
import { Names, Scenario, kindIcon, missing, sentence, whereOf } from '../../core/scenarios';
import { Session } from '../../core/session';
import { Toasts } from '../../core/toasts';
import { t } from '../../core/translation';
import { Trash } from '../../core/trash';
import { MenuAction, MoreMenu } from '../../shared/more-menu';
import { Pager } from '../../shared/pager';

/** Des scénarios et leurs gestes : tous ceux du compte, ou ceux d'un appareil. */
@Component({
  selector: 'kiwibi-scenario-list',
  imports: [MoreMenu, Pager, RouterLink, TranslatePipe],
  template: `
    <ul class="kb-rows">
      @for (row of pages.rows(); track row.one.id) {
        <li class="kb-openable" [class.kb-fresh]="fresh()(row.one.id)" [attr.aria-label]="row.one.name">
          <i class="bi" [class]="'kb-step when ' + row.icon" aria-hidden="true"></i>
          <div class="what">
            @if (session.canManage()) { <a class="kb-open text-break" [routerLink]="['/automations', row.one.id]">{{ row.one.name }}</a> } @else { <strong class="text-break">{{ row.one.name }}</strong> }
            <div class="small text-break kb-sentence">{{ row.text }}</div>
            @if (row.one.suspended; as reason) {
              <div class="small text-break kb-warning"><i class="bi bi-exclamation-circle" aria-hidden="true"></i> {{ 'Suspendu par Kiwibi : {{reason}}' | translate: { reason: reason } }}</div>
            } @else if (!row.one.enabled) {
              <div class="small"><i class="bi bi-pause-fill" aria-hidden="true"></i> {{ 'Suspendu' | translate }}</div>
            }
            @if (row.paused) { <div class="small"><i class="bi bi-pause-circle" aria-hidden="true"></i> {{ "En pause pour l'instant" | translate }}</div> }
            <div class="small text-secondary text-break">{{ row.last }}</div>
          </div>
          @if (session.canManage()) { <kiwibi-more [label]="more(row.one.name)" [actions]="actionsFor(row.one)" /> }
        </li>
      }
    </ul>
    <kiwibi-pager [label]="'scénarios' | translate" [current]="pages.page()" [total]="pages.total()" [size]="pages.size" (choose)="pages.choose($event)" />
  `,
})
export class ScenarioList {
  readonly scenarios = input.required<readonly Scenario[]>();
  readonly names = input.required<Names>();
  /** Le lieu de cet appareil, ou ce lieu, est en pause. */
  readonly paused = input.required<(where: string) => boolean>();
  /** Celui-ci vient d'être créé. */
  readonly fresh = input<(id: string) => boolean>(() => false);
  /** Un scénario a changé : à relire. */
  readonly changed = output();

  private readonly http = inject(HttpClient);
  private readonly trash = inject(Trash);
  private readonly toasts = inject(Toasts);
  protected readonly session = inject(Session);
  protected readonly more = (name: string) => t('Autres actions pour {{name}}', { name });

  protected readonly pages = localPages(computed(() => this.scenarios().map((one) => ({
    one, paused: one.enabled && this.paused()(whereOf(one)),
    icon: kindIcon(one.kind),
    // Un appareil supprimé, une commande que la carte n'a plus : la phrase serait fausse.
    text: missing(one, this.names()).length ? t('À revoir : un appareil, une commande ou une personne n’est plus là.') : sentence(one, this.names()),
    last: lastText(one.last, this.names()),
  }))));

  protected actionsFor(one: Scenario): MenuAction[] {
    const [name, link] = [one.name, `/automations/${one.id}`];
    return [
      { icon: 'bi-pencil', name: t('Modifier'), label: t('Modifier {{name}}', { name }), link },
      { icon: 'bi-play-circle', name: t('Essayer'), label: t('Essayer {{name}}', { name }), link, params: { show: 'try' } },
      { icon: 'bi-clock-history', name: t("Ce qui s'est passé"), label: t("Ce qui s'est passé pour {{name}}", { name }), link, params: { show: 'runs' } },
      one.enabled
        ? { icon: 'bi-pause-circle', name: t('Suspendre'), label: t('Suspendre {{name}}', { name }), run: () => this.toggle(one) }
        : { icon: 'bi-play-circle', name: t('Reprendre'), label: t('Reprendre {{name}}', { name }), run: () => this.toggle(one) },
      { icon: 'bi-trash', name: t('Mettre à la corbeille'), label: t('Mettre {{name}} à la corbeille', { name }), danger: true, run: () => this.remove(one) },
    ];
  }

  protected async toggle(scenario: Scenario): Promise<void> {
    try {
      await firstValueFrom(this.http.put(`/api/scenarios/${scenario.id}/enabled`, { enabled: !scenario.enabled }));
    } catch (error) {
      this.toasts.failure(errorMessage(error));
    }
    this.changed.emit();
  }

  protected async remove(scenario: Scenario): Promise<void> {
    await this.trash.put({
      kind: 'scenario', id: scenario.id, name: scenario.name,
      heading: t('Mettre un scénario à la corbeille'),
      text: t('« {{name}} » ne partira plus.', { name: scenario.name }),
      url: `/api/scenarios/${scenario.id}`,
      after: () => this.changed.emit(),
    });
  }
}
