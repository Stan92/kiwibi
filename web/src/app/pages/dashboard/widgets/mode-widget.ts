import { Component, computed, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { Clock } from '../../../core/clock';
import { HouseMode, Modes, PlaceMode, houseModes, isEmpty, modeDetail } from '../../../core/modes';
import { Scenes } from '../../../core/scenes';
import { Session } from '../../../core/session';
import { Dialogs } from '../../../shared/dialogs';

/** Le mode de la maison d'un lieu : quatre boutons. */
@Component({
  selector: 'kiwibi-mode-widget',
  imports: [RouterLink, TranslatePipe],
  template: `
    @if (place(); as one) {
      <div class="kb-modes" role="group" [attr.aria-label]="name()">
        @for (mode of houseModes; track mode.code) {
          <button type="button" [class.on]="one.mode === mode.code" [attr.aria-pressed]="one.mode === mode.code" (click)="press(one, mode.code)">
            <i class="bi" [class]="mode.icon" aria-hidden="true"></i>{{ mode.name | translate }}
          </button>
        }
      </div>
      <div class="kb-tile-foot">
        <span role="status">{{ where() ? where() + (detail() ? ' · ' : '') : '' }}{{ detail() }}</span>
        @if (session.canManage()) {
          <a routerLink="/modes" [attr.aria-label]="'Régler les modes : {{name}}' | translate: { name: one.placeName }">{{ 'Régler' | translate }}</a>
        }
      </div>
    }
  `,
})
export class ModeWidget {
  readonly placeId = input.required<string>();
  /** « Mode de la maison », avec le lieu s'il y en a plusieurs. */
  readonly name = input.required<string>();
  /** Le lieu à écrire, s'il y en a plusieurs. */
  readonly where = input('');

  private readonly clock = inject(Clock);
  private readonly dialogs = inject(Dialogs);
  private readonly modes = inject(Modes);
  private readonly scenes = inject(Scenes);
  protected readonly session = inject(Session);
  protected readonly houseModes = houseModes;
  protected readonly place = computed(() => this.modes.used().find((one) => one.placeId === this.placeId()));
  protected readonly detail = computed(() => (this.place() ? modeDetail(this.place()!, new Date(this.clock.now())) : ''));

  protected async press(place: PlaceMode, mode: HouseMode): Promise<void> {
    // Le mode en cours n'a plus rien à dire, sauf sa date de retour.
    if (place.mode === mode && !isEmpty(mode)) return;
    const { ModeDialog } = await import('../../modes/mode-dialog');
    const { launched } = await this.dialogs.open(ModeDialog, { place, mode });
    const scene = this.scenes.find(launched?.scene);
    if (!launched || !scene) return;
    const { SceneRunDialog } = await import('../../scenes/scene-run');
    await this.dialogs.open(SceneRunDialog, { scene, launched: launched.run });
  }
}
