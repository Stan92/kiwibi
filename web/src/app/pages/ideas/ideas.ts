import { Injectable, inject } from '@angular/core';
import { Router } from '@angular/router';
import { Assistant } from '../../core/assistant';
import { Catalog } from '../../core/catalog';
import { Park } from '../../core/park';
import { ScenarioDevice } from '../../core/scenarios';
import { targetsOf } from '../../core/targets';
import { Toasts } from '../../core/toasts';
import { t } from '../../core/translation';
import { Dialogs } from '../../shared/dialogs';
import { RuleDialog } from '../alerts/rule-dialog';
import { ScheduleDialog } from '../devices/schedule-dialog';
import { homes } from './homes';
import { IdeaDialog } from './idea-dialog';

/** « Trouver une idée », d'où que l'on vienne : la fenêtre, ce qu'elle ouvre ensuite, et le retour là où c'est rangé. */
// Fourni par chaque page : l'assistant n'existe qu'à l'intérieur du cadre, et ces fenêtres ne se chargent qu'avec elles.
@Injectable()
export class Ideas {
  private readonly dialogs = inject(Dialogs);
  private readonly router = inject(Router);
  private readonly toasts = inject(Toasts);
  private readonly assistant = inject(Assistant);
  private readonly catalog = inject(Catalog);
  private readonly park = inject(Park);

  /** Les appareils qui ont au moins une commande à programmer. */
  choices(devices: readonly ScenarioDevice[]) {
    return devices
      .map((device) => ({
        device, name: t('{{device}} ({{place}})', { device: device.name, place: this.park.placeName(device.placeId) }),
        targets: targetsOf(device, this.catalog.of(device.id)),
      }))
      .filter((choice) => choice.targets.length);
  }

  /** « device » : l'appareil d'où l'on vient. Rend vrai si quelque chose a été créé. */
  async find(device?: string): Promise<boolean> {
    const { done, next, recipe } = await this.dialogs.open(IdeaDialog, { device, assistant: this.assistant }, true);
    if (done) return this.show(homes[recipe().makes]);
    switch (next?.to) {
      case 'kiwa':
        this.assistant.want(next.question);
        return false;
      case 'compose':
        await this.router.navigate(['/automations/new'], { queryParams: { device } });
        return false;
      case 'plan':
        return this.plan(next.devices);
      case 'rule':
        return (await this.dialogs.open(RuleDialog, { devices: next.devices, draft: next.draft })).done && this.show(homes.rule);
      default:
        return false;
    }
  }

  /** Programmer une commande de l'un de ces appareils. */
  async plan(devices: readonly ScenarioDevice[]): Promise<boolean> {
    return (await this.dialogs.open(ScheduleDialog, { choices: this.choices(devices) })).done && this.show(homes.schedule);
  }

  /** Rangé dans la page où l'on est : elle s'ouvre au bon onglet. Ailleurs, on ne la quitte pas : un message y mène. */
  private show({ link, params, said }: (typeof homes)['rule']): true {
    if (this.router.url.split('?')[0] === link) {
      if (params) void this.router.navigate([], { queryParams: params, queryParamsHandling: 'merge', replaceUrl: true });
      this.toasts.success(t("C'est actif."));
    } else {
      this.toasts.offer(t(said), { label: t('Voir'), run: () => this.router.navigate([link], { queryParams: params }) });
    }
    return true;
  }
}
