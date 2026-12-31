import { Trash } from '../../core/trash';
import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { AlertRule, RuleDraft } from '../../core/alerts';
import { t } from '../../core/translation';
import { Dialogs } from '../../shared/dialogs';
import { MenuAction } from '../../shared/more-menu';
import { isAway } from '../../core/silence';
import { AwayDialog } from './away-dialog';
import { RuleDialog } from './rule-dialog';

/** Les textes d'une règle, communs à la page « Alertes » et à celle d'un appareil. */
export const ruleLabels = {
  more: (name: string) => t('Autres actions pour {{name}}', { name }),
};

/** Ce qu'on peut faire d'une règle, depuis la page « Alertes » ou depuis celle d'un appareil. Rend vrai si c'est fait. */
@Injectable({ providedIn: 'root' })
export class RuleActions {
  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);
  private readonly trash = inject(Trash);

  /** « device » : pour une nouvelle règle sur ce seul appareil ; « draft » : une nouvelle règle déjà remplie. */
  async edit(rule: AlertRule | null, device: { id: string; name: string } | null = null, draft: RuleDraft | null = null): Promise<boolean> {
    return (await this.dialogs.open(RuleDialog, { rule, device, draft })).done;
  }

  /** Les gestes d'une règle, pour son bouton « … ». */
  menu(rule: AlertRule, on: { edit: () => unknown; toggle: () => unknown; remove: () => unknown; away: () => unknown }): MenuAction[] {
    const name = rule.name;
    return [
      { icon: 'bi-pencil', name: t('Modifier'), label: t('Modifier {{name}}', { name }), run: on.edit },
      ...(rule.kind === 'silence' && rule.enabled ? [isAway(rule.awayUntil, new Date())
        ? { icon: 'bi-house-check', name: t("Quelqu'un est revenu"), label: t("{{name}} : quelqu'un est revenu", { name }), run: on.away }
        : { icon: 'bi-house-dash', name: t('Personne à la maison'), label: t('{{name}} : personne à la maison', { name }), run: on.away }] : []),
      rule.enabled
        ? { icon: 'bi-pause-circle', name: t('Suspendre'), label: t('Suspendre {{name}}', { name }), run: on.toggle }
        : { icon: 'bi-play-circle', name: t('Reprendre'), label: t('Reprendre {{name}}', { name }), run: on.toggle },
      { icon: 'bi-trash', name: t('Mettre à la corbeille'), label: t('Mettre {{name}} à la corbeille', { name }), danger: true, run: on.remove },
    ];
  }

  /** « Personne à la maison », jusqu'à une date ; ou le retour, tout de suite. */
  async away(rule: AlertRule): Promise<boolean> {
    if (!isAway(rule.awayUntil, new Date())) return (await this.dialogs.open(AwayDialog, { rule })).done;
    return this.dialogs.confirm(
      t("Quelqu'un est revenu"), t('« {{name}} » surveille de nouveau, dès maintenant.', { name: rule.name }), t('Reprendre'),
      () => firstValueFrom(this.http.put(`/api/alert-rules/${rule.id}/away`, { until: null })),
    );
  }

  /** Suspendue, une règle ne prévient plus ; ses alertes en cours se ferment. */
  toggle(rule: AlertRule): Promise<boolean> {
    const change = () => firstValueFrom(this.http.put(`/api/alert-rules/${rule.id}`, { ...rule, enabled: !rule.enabled }));
    return rule.enabled
      ? this.dialogs.confirm(
          t('Suspendre une règle'),
          t('« {{name}} » ne préviendra plus, et ses alertes en cours seront fermées.{{scope}}', { name: rule.name, scope: this.scope(rule) }),
          t('Suspendre'), change,
        )
      : this.dialogs.confirm(
          t('Reprendre une règle'), t('« {{name}} » préviendra de nouveau.{{scope}}', { name: rule.name, scope: this.scope(rule) }), t('Reprendre'), change,
        );
  }

  /** « after » relit la page, après la mise à la corbeille comme après « Annuler ». */
  remove(rule: AlertRule, after: () => unknown): Promise<boolean> {
    return this.trash.put({
      kind: 'alertRule', id: rule.id, name: rule.name,
      heading: t('Mettre une règle à la corbeille'),
      text: t('« {{name}} » ne préviendra plus, et ses alertes ne seront plus montrées.{{scope}}', { name: rule.name, scope: this.scope(rule) }),
      url: `/api/alert-rules/${rule.id}`,
      after,
    });
  }

  /** Depuis la page d'un appareil, on peut oublier que la règle en touche d'autres. */
  private scope(rule: AlertRule): string {
    if (rule.roomId) return rule.target && t(' Elle vaut pour tous les appareils de la pièce « {{room}} ».', { room: rule.target });
    return rule.placeId ? t(' Elle vaut pour tous les appareils du lieu « {{place}} ».', { place: rule.target }) : '';
  }
}
