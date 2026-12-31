import { Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { Clock } from '../../core/clock';
import { HouseMode, Modes, PlaceMode, houseModes, isEmpty, modeDetail } from '../../core/modes';
import { Park } from '../../core/park';
import { Scenes } from '../../core/scenes';
import { Session } from '../../core/session';
import { t } from '../../core/translation';
import { Dialogs } from '../../shared/dialogs';

/** Le mode de la maison, sur l'accueil : une rangée par lieu qui s'en sert. Rien pour les autres. */
@Component({
  selector: 'kiwibi-modes',
  imports: [RouterLink, TranslatePipe],
  template: `
    @for (row of rows(); track row.place.placeId) {
      <section [attr.aria-label]="row.title">
        <div class="kb-head mb-2">
          <h2 class="h3 mb-0">{{ row.title }}</h2>
          @if (session.canManage()) {
            <a class="btn btn-plain btn-sm" routerLink="/modes" [attr.aria-label]="settle(row.place.placeName)"><i class="bi bi-sliders me-1" aria-hidden="true"></i>{{ 'Régler' | translate }}</a>
          }
        </div>
        <div class="kb-modes" role="group" [attr.aria-label]="row.title">
          @for (one of houseModes; track one.code) {
            <button type="button" [class.on]="row.place.mode === one.code" [attr.aria-pressed]="row.place.mode === one.code" (click)="press(row.place, one.code)">
              <i class="bi" [class]="one.icon" aria-hidden="true"></i>{{ one.name | translate }}
            </button>
          }
        </div>
        @if (row.detail) { <p class="small text-secondary mt-2 mb-0" role="status">{{ row.detail }}</p> }
      </section>
    }
  `,
  host: { class: 'kb-mode-list' },
})
export class ModeList {
  private readonly clock = inject(Clock);
  private readonly dialogs = inject(Dialogs);
  private readonly modes = inject(Modes);
  private readonly park = inject(Park);
  private readonly scenes = inject(Scenes);
  protected readonly session = inject(Session);
  protected readonly houseModes = houseModes;
  protected readonly settle = (name: string) => t('Régler les modes : {{name}}', { name });

  protected readonly rows = computed(() => this.modes.used().map((place) => ({
    place, title: (this.park.places()?.length ?? 0) > 1 ? place.placeName : t('Mode de la maison'), detail: modeDetail(place, new Date(this.clock.now())),
  })));

  protected async press(place: PlaceMode, mode: HouseMode): Promise<void> {
    // Le mode en cours n'a plus rien à dire, sauf sa date de retour.
    if (place.mode === mode && !isEmpty(mode)) return;
    const { ModeDialog } = await import('../modes/mode-dialog');
    const { launched } = await this.dialogs.open(ModeDialog, { place, mode });
    const scene = this.scenes.find(launched?.scene);
    if (!launched || !scene) return;
    const { SceneRunDialog } = await import('../scenes/scene-run');
    await this.dialogs.open(SceneRunDialog, { scene, launched: launched.run });
  }
}
