import { httpResource } from '@angular/common/http';
import { Component, computed, inject, input } from '@angular/core';
import { AlertRule, RuleChanges, ruleText } from '../../core/alerts';
import { Catalog } from '../../core/catalog';
import { Clock } from '../../core/clock';
import { latest } from '../../core/latest';
import { localPages } from '../../core/local-pages';
import { Session } from '../../core/session';
import { awayText, isAway } from '../../core/silence';
import { t } from '../../core/translation';
import { TranslatePipe } from '@ngx-translate/core';
import { MenuAction, MoreMenu } from '../../shared/more-menu';
import { Pager } from '../../shared/pager';
import { RuleActions, ruleLabels } from './rule-actions';

/** Les règles qui surveillent un appareil : les siennes, et celles de son lieu. */
@Component({
  selector: 'kiwibi-device-rules',
  imports: [MoreMenu, Pager, TranslatePipe],
  template: `
    <div class="card-body d-flex flex-wrap align-items-center justify-content-between gap-2">
      <span class="text-secondary">{{ 'Les règles de cet appareil, et celles de tout son lieu.' | translate }}</span>
      @if (session.canManage()) {
        <button type="button" class="btn btn-primary" (click)="edit(null)">
          <i class="bi bi-plus-lg me-1" aria-hidden="true"></i>{{ 'Ajouter une règle' | translate }}
        </button>
      }
    </div>
    @if (resource.error()) {
      <p class="card-body pt-0 mb-0" role="alert">
        {{ "Les règles n'ont pas pu être lues." | translate }}
        <button type="button" class="btn btn-link p-0 align-baseline" (click)="resource.reload()">{{ 'Réessayer' | translate }}</button>
      </p>
    } @else if (rows().length) {
      <div class="table-responsive">
        <table class="table table-striped kb-table">
          <thead>
            <tr>
              <th scope="col">{{ 'Règle' | translate }}</th>
              <th scope="col" class="d-none d-md-table-cell">{{ 'Condition' | translate }}</th>
              <th scope="col" class="d-none d-md-table-cell">{{ 'Surveille' | translate }}</th>
              <th scope="col">{{ 'État' | translate }}</th>
              @if (session.canManage()) {
                <th scope="col" class="kb-fit"><span class="visually-hidden">{{ 'Actions' | translate }}</span></th>
              }
            </tr>
          </thead>
          <tbody>
            @for (row of pages.rows(); track row.rule.id) {
              <tr class="kb-openable">
                <td>
                  @if (session.canManage()) { <button type="button" class="kb-open text-break" (click)="edit(row.rule)">{{ row.rule.name }}</button> } @else { <strong class="text-break">{{ row.rule.name }}</strong> }
                  @if (row.rule.urgent) { <span class="kb-urgent"><i class="bi bi-exclamation-triangle-fill" aria-hidden="true"></i> {{ 'Urgente' | translate }}</span> }
                  <div class="d-md-none small text-secondary">{{ row.text }}</div>
                  <div class="d-md-none small">{{ row.scope }}</div>
                  @if (row.away) { <div class="small text-secondary"><i class="bi bi-house-dash" aria-hidden="true"></i> {{ row.away }}</div> }
                </td>
                <td class="d-none d-md-table-cell">{{ row.text }}</td>
                <td class="d-none d-md-table-cell">
                  <i class="bi text-secondary" [class]="row.rule.deviceId ? 'bi-cpu' : row.rule.roomId ? 'bi-house' : 'bi-geo-alt'" aria-hidden="true"></i> {{ row.scope }}
                </td>
                <td class="text-nowrap">
                  @if (row.rule.enabled) {
                    <span class="kb-state">{{ 'Active' | translate }}</span>
                  } @else {
                    <span class="text-secondary"><i class="bi bi-pause-fill" aria-hidden="true"></i> {{ 'Suspendue' | translate }}</span>
                  }
                </td>
                @if (session.canManage()) {
                  <td class="kb-fit">
                    <kiwibi-more [label]="labels.more(row.rule.name)" [actions]="actionsFor(row.rule)" />
                  </td>
                }
              </tr>
            }
          </tbody>
        </table>
      </div>
      <kiwibi-pager [label]="'règles' | translate" [current]="pages.page()" [total]="pages.total()" [size]="pages.size" (choose)="pages.choose($event)" />
    } @else if (list()) {
      <p class="card-body pt-0 text-secondary mb-0">{{ 'Aucune règle ne surveille cet appareil : Kiwibi ne prévient de rien.' | translate }}</p>
    }
  `,
})
export class DeviceRules {
  readonly device = input.required<{ id: string; name: string }>();

  private readonly catalog = inject(Catalog);
  private readonly actions = inject(RuleActions);
  private readonly clock = inject(Clock);
  protected readonly session = inject(Session);
  protected readonly labels = ruleLabels;

  private readonly deviceId = computed(() => this.device().id);
  protected readonly resource = httpResource<AlertRule[]>(() => ({ url: '/api/alert-rules', params: { device: this.deviceId() } }));
  protected readonly list = latest(this.resource, this.deviceId);
  protected readonly rows = computed(() =>
    (this.list() ?? []).map((rule) => ({
      rule, text: ruleText(rule, this.catalog.of(this.deviceId())),
      away: rule.enabled && isAway(rule.awayUntil, new Date(this.clock.now())) ? awayText(rule.awayUntil!, new Date(this.clock.now())) : null,
      scope: rule.deviceId ? t('Cet appareil') : rule.roomId ? t('La pièce « {{room}} »', { room: rule.target }) : t('Tout le lieu « {{place}} »', { place: rule.target }),
    })),
  );
  protected readonly pages = localPages(this.rows);

  constructor() {
    inject(RuleChanges).follow(() => this.resource.reload());
  }

  protected async edit(rule: AlertRule | null): Promise<void> {
    if (await this.actions.edit(rule, rule ? null : this.device())) this.resource.reload();
  }

  protected actionsFor(rule: AlertRule): MenuAction[] {
    return this.actions.menu(rule, { edit: () => this.edit(rule), toggle: () => this.toggle(rule), remove: () => this.remove(rule), away: () => this.leave(rule) });
  }

  private async leave(rule: AlertRule): Promise<void> {
    if (await this.actions.away(rule)) this.resource.reload();
  }

  protected async toggle(rule: AlertRule): Promise<void> {
    if (await this.actions.toggle(rule)) this.resource.reload();
  }

  protected async remove(rule: AlertRule): Promise<void> {
    await this.actions.remove(rule, () => this.resource.reload());
  }
}
