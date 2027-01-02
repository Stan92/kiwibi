import { Component, computed, inject, input } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { Clock } from '../../../core/clock';
import { Scenes } from '../../../core/scenes';
import { SceneActions } from '../../scenes/scene-actions';
import { Described } from '../home-board';

/** Une ambiance : toute la tuile se touche. */
@Component({
  selector: 'kiwibi-scene-widget',
  imports: [TranslatePipe],
  template: `
    @if (scene(); as one) {
      <button type="button" class="kb-tile-press" [attr.aria-label]="'Lancer « {{name}} »' | translate: { name: one.name }" (click)="actions.launch(one)">
        <span class="kb-tile-icon" aria-hidden="true"><i class="bi" [class]="shown().icon"></i></span>
        <i class="bi bi-play-circle kb-tile-go" aria-hidden="true"></i>
        <span class="what"><strong>{{ one.name }}</strong><small>{{ shown().text }}</small></span>
      </button>
      @if (back()) {
        <button type="button" class="kb-scene-back" [attr.aria-label]="'« {{name}} » : remettre comme avant' | translate: { name: one.name }" (click)="actions.launch(one, true)">
          <i class="bi bi-arrow-counterclockwise" aria-hidden="true"></i>{{ 'Remettre comme avant' | translate }}
        </button>
      }
    }
  `,
})
export class SceneWidget {
  readonly id = input.required<string>();
  readonly shown = input.required<Described>();

  private readonly clock = inject(Clock);
  private readonly scenes = inject(Scenes);
  protected readonly actions = inject(SceneActions);
  protected readonly scene = computed(() => this.scenes.find(this.id()));
  protected readonly back = computed(() => Date.parse(this.scene()?.backUntil ?? '') > this.clock.now());
}
