import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, input, output, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { Comparison } from '../../core/alerts';
import { Catalog } from '../../core/catalog';
import { errorMessage } from '../../core/errors';
import { Unusual } from '../../core/home';
import { Rooms } from '../../core/rooms';
import { Session } from '../../core/session';
import { Toasts } from '../../core/toasts';
import { mark, t } from '../../core/translation';
import { Dialogs } from '../../shared/dialogs';

/** Seules ces deux mesures sont suivies par le serveur. */
const looks: Record<string, { icon: string } & Record<Comparison, string>> = {
  temperature: { icon: 'bi-thermometer-half', above: mark("plus chaud que d'habitude"), below: mark("plus froid que d'habitude") },
  humidity: { icon: 'bi-droplet', above: mark("plus humide que d'habitude"), below: mark("plus sec que d'habitude") },
};

/** « Inhabituel » : ce qui sort des valeurs de tous les jours. Ni alerte, ni couleur, et rien s'il n'y a rien à dire. */
@Component({
  selector: 'kiwibi-unusual',
  imports: [RouterLink, TranslatePipe],
  template: `
    @if (lines().length) {
      <section class="card kb-state-card unusual" aria-labelledby="unusual-title">
        <div class="kb-state-head">
          <div>
            <h2 class="h3 mb-0" id="unusual-title">{{ 'Inhabituel' | translate }}</h2>
            <span class="small text-secondary">{{ "Ce n'est pas forcément un problème." | translate }}</span>
          </div>
        </div>
        <ul>
          @for (line of lines(); track line.one.id) {
            <li>
              <i class="bi {{ line.icon }}" aria-hidden="true"></i>
              <div class="kb-shrink">
                <strong class="d-block text-break">{{ line.title }}</strong>
                <span class="small text-secondary text-break">{{ line.detail }}</span>
              </div>
              <div class="d-flex flex-wrap gap-2">
                <a
                  class="btn btn-plain" [routerLink]="['/devices', line.one.deviceId]" [queryParams]="{ tab: 'measures', metric: line.one.metric }"
                  [attr.aria-label]="about('Voir la courbe' | translate, line.title)"
                >{{ 'Voir la courbe' | translate }}</a>
                @if (session.canManage()) {
                  <button type="button" class="btn btn-plain" [attr.aria-label]="about('Me prévenir' | translate, line.title)" (click)="warn(line.one)">{{ 'Me prévenir' | translate }}</button>
                  <button
                    type="button" class="btn btn-plain" [disabled]="busy()" [title]="'L\\'accueil n\\'en parle plus pendant 7 jours, pour tout le compte. Vos alertes continuent.' | translate"
                    [attr.aria-label]="about(&quot;C'est normal&quot; | translate, line.title)" (click)="accept(line.one)"
                  >{{ "C'est normal" | translate }}</button>
                }
              </div>
            </li>
          }
        </ul>
      </section>
    }
  `,
})
export class UnusualCard {
  private readonly http = inject(HttpClient);
  private readonly catalog = inject(Catalog);
  private readonly dialogs = inject(Dialogs);
  private readonly rooms = inject(Rooms);
  private readonly toasts = inject(Toasts);
  protected readonly session = inject(Session);

  readonly unusual = input.required<Unusual[]>();
  /** Une mesure dite normale, ou une règle créée : l'accueil est à relire. */
  readonly changed = output<void>();

  protected readonly busy = signal(false);

  protected readonly lines = computed(() => this.unusual().flatMap((one) => {
    const look = looks[one.metric.split('.', 1)[0]];
    if (!look) return [];
    const words = this.catalog.of(one.deviceId);
    return [{
      one, icon: look.icon, title: t('{{name}} : {{value}}', { name: one.deviceName, value: t(look[one.side]) }),
      detail: t("{{value}}, d'habitude {{range}} à cette heure · {{where}}", {
        value: words.measure(one), range: words.range(one.metric, one.low, one.high), where: this.rooms.where(one),
      }),
    }];
  }));

  protected about(what: string, name: string): string {
    return t('{{name}} : {{value}}', { name, value: what });
  }

  /** Une règle déjà remplie : la personne la relit, et l'enregistre ou non. La fenêtre n'est chargée qu'ici. */
  protected async warn(one: Unusual): Promise<void> {
    const { RuleDialog } = await import('../alerts/rule-dialog');
    const device = { id: one.deviceId, name: one.deviceName };
    const draft = {
      name: '', placeId: one.placeId, deviceId: one.deviceId, kind: 'measure' as const, signal: one.metric.split('.', 1)[0], state: null,
      comparison: one.side, threshold: one.notice, minutes: 60,
    };
    if ((await this.dialogs.open(RuleDialog, { device, draft })).done) this.changed.emit();
  }

  protected async accept(one: Unusual): Promise<void> {
    this.busy.set(true);
    try {
      await firstValueFrom(this.http.post(`/api/unusual/${one.id}/normal`, null));
      this.changed.emit();
    } catch (error) {
      this.toasts.failure(errorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }
}
