import { httpResource } from '@angular/common/http';
import { Component, computed, inject, linkedSignal, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { Alert, AlertRule, OpenAlerts, RuleChanges, RuleDraft, alertText, outageCause, outageTitle, ruleText } from '../../core/alerts';
import { Catalog } from '../../core/catalog';
import { Clock } from '../../core/clock';
import { dateTime } from '../../core/format';
import { freshIn } from '../../core/fresh';
import { latest } from '../../core/latest';
import { localPages } from '../../core/local-pages';
import { Page } from '../../core/models';
import { Park } from '../../core/park';
import { refreshOnChange, reloader } from '../../core/refresh';
import { Session } from '../../core/session';
import { awayText, isAway } from '../../core/silence';
import { mark, t } from '../../core/translation';
import { Band } from '../../shared/band';
import { EmptyState } from '../../shared/empty-state';
import { MenuAction, MoreMenu } from '../../shared/more-menu';
import { Pager } from '../../shared/pager';
import { Ideas } from '../ideas/ideas';
import { RuleActions, ruleLabels } from './rule-actions';

/** Les noms sont des clés, traduits à l'ouverture de la fenêtre. */
const examples: Omit<RuleDraft, 'placeId' | 'deviceId'>[] = [
  { name: mark('Appareil hors ligne'), kind: 'offline', signal: null, comparison: null, threshold: null, minutes: 30 },
  { name: mark('Batterie faible'), kind: 'measure', signal: 'battery', comparison: 'below', threshold: 20, minutes: 0 },
  { name: mark('Trop chaud'), kind: 'measure', signal: 'temperature', comparison: 'above', threshold: 28, minutes: 0 },
  { name: mark('Personne détectée'), kind: 'event', signal: 'person', comparison: null, threshold: null, minutes: 0 },
];

/** Les alertes, en cours ou passées, et les règles qui les déclenchent. */
@Component({
  imports: [Band, EmptyState, MoreMenu, Pager, RouterLink, TranslatePipe],
  templateUrl: './alerts.html',
  providers: [Ideas],
})
export class Alerts {
  private readonly actions = inject(RuleActions);
  private readonly ideas = inject(Ideas);
  private readonly catalog = inject(Catalog);
  protected readonly park = inject(Park);
  protected readonly session = inject(Session);
  protected readonly open = inject(OpenAlerts);
  protected readonly labels = ruleLabels;

  /** Seulement celles en cours, ou toutes. */
  protected readonly onlyOpen = signal(true);
  protected readonly number = linkedSignal({ source: this.onlyOpen, computation: () => 1 });
  protected readonly alertsResource = httpResource<Page<Alert>>(() => ({
    url: '/api/alerts', params: { open: this.onlyOpen(), page: this.number() },
  }));
  protected readonly list = latest(this.alertsResource);
  protected readonly alerts = computed(() =>
    (this.list()?.items ?? []).map((alert) => {
      const outage = alert.outage ?? null;
      // L'appareil qui parle pour les autres peut être revenu avant eux : c'est la coupure qui compte.
      const [since, end] = outage ? [outage.since, outage.endedAt] : [alert.since, alert.closedAt];
      return {
        alert, text: alertText(alert, this.catalog.of(alert.deviceId)), since: dateTime(since), closed: end ? dateTime(end) : null,
        outage: outage && { ...outage, title: outageTitle(outage, alert.placeName), cause: outageCause(outage) },
      };
    }),
  );

  protected readonly rulesResource = httpResource<AlertRule[]>(() => '/api/alert-rules');
  private readonly ruleList = latest(this.rulesResource);
  /** La règle qui vient d'être créée se voit : en haut de la liste, en couleur. */
  protected readonly fresh = freshIn(() => this.ruleList()?.map((rule) => rule.id) ?? []);
  protected readonly loaded = computed(() => this.ruleList() !== null);
  protected readonly rules = computed(() =>
    this.fresh.first(this.ruleList() ?? [], (rule) => rule.id).map((rule) => ({ rule, text: ruleText(rule, rule.deviceId ? this.catalog.of(rule.deviceId) : this.catalog.all()), away: this.away(rule) })),
  );
  protected readonly rulePages = localPages(this.rules);
  protected readonly failed = computed(() => !!this.alertsResource.error() || !!this.rulesResource.error());

  /** Des règles toutes prêtes pour un compte qui n'en a pas : seulement sur ce que ses cartes connaissent. */
  protected readonly examples = computed(() => {
    const words = this.catalog.all();
    return examples
      .filter((draft) => !draft.signal || words.signal(draft.signal))
      .map((draft) => ({ draft, label: draft.kind === 'event' ? words.name(draft.signal!) : ruleText(draft, words) }));
  });

  private readonly clock = inject(Clock);
  private away({ enabled, awayUntil }: AlertRule): string | null {
    const now = new Date(this.clock.now());
    return enabled && isAway(awayUntil, now) ? awayText(awayUntil!, now) : null;
  }

  /** Relues même si une lecture était déjà en route : elle peut être partie avant le changement. */
  private readonly reloadAlerts = reloader(this.alertsResource);
  private readonly reloadRules = reloader(this.rulesResource);

  constructor() {
    refreshOnChange(this.reloadAlerts);
    inject(RuleChanges).follow(this.reloadRules);
  }

  protected reload(): void {
    this.reloadAlerts();
    this.reloadRules();
  }

  protected async edit(rule: AlertRule): Promise<void> {
    if (await this.actions.edit(rule)) this.reload();
  }

  /** Un exemple ouvre la fenêtre déjà remplie, sur le premier lieu : tout s'y change avant d'enregistrer. Son nom, une clé, y est traduit. */
  protected start(draft: Omit<RuleDraft, 'placeId' | 'deviceId'>): Promise<void> {
    const placeId = this.park.places()?.[0]?.id ?? null;
    return this.create(() => this.actions.edit(null, null, { ...draft, name: t(draft.name), placeId, deviceId: null }));
  }

  protected add(): Promise<void> {
    return this.create(() => this.actions.edit(null));
  }

  protected find(): Promise<void> {
    return this.create(() => this.ideas.find());
  }

  private async create(open: () => Promise<boolean>): Promise<void> {
    this.fresh.mark();
    if (!(await open())) return;
    this.rulePages.choose(1);
    this.reload();
  }

  protected actionsFor(rule: AlertRule): MenuAction[] {
    return this.actions.menu(rule, { edit: () => this.edit(rule), toggle: () => this.toggle(rule), remove: () => this.remove(rule), away: () => this.leave(rule) });
  }

  private async leave(rule: AlertRule): Promise<void> {
    if (await this.actions.away(rule)) this.reload();
  }

  protected async toggle(rule: AlertRule): Promise<void> {
    if (await this.actions.toggle(rule)) this.reload();
  }

  protected async remove(rule: AlertRule): Promise<void> {
    await this.actions.remove(rule, () => this.reload());
  }
}
