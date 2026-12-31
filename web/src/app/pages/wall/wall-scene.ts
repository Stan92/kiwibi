import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, input, linkedSignal, output, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { Clock } from '../../core/clock';
import { errorMessage } from '../../core/errors';
import { lookOf } from '../../core/scenes';
import { t } from '../../core/translation';
import { WallSceneView } from '../../core/walls';
import { WallSaid } from './wall-button';

/** Une ambiance de l'écran : la toucher la lance ; pendant dix minutes, un second bouton remet comme avant. */
@Component({
  selector: 'kiwibi-wall-scene',
  imports: [TranslatePipe],
  template: `
    @if (one(); as scene) {
      <article class="kb-wall-tile kb-wall-scene">
        <button type="button" class="kb-wall-scene-run" [disabled]="busy()" [attr.aria-label]="runLabel(scene.name)" (click)="press(scene, false)">
          <span class="kb-kind large {{ look().tone }}" aria-hidden="true"><i class="bi" [class]="look().icon"></i></span>
          <strong class="text-break">{{ scene.name }}</strong>
        </button>
        @if (back()) {
          <button type="button" class="btn btn-plain" [disabled]="busy()" [attr.aria-label]="backLabel(scene.name)" (click)="press(scene, true)">
            <i class="bi bi-arrow-counterclockwise me-2" aria-hidden="true"></i>{{ 'Remettre comme avant' | translate }}
          </button>
        }
      </article>
    } @else {
      <article class="kb-wall-tile"><p class="kb-wall-metric mb-0">{{ "Cette ambiance n'existe plus." | translate }}</p></article>
    }
  `,
})
export class WallScene {
  private readonly http = inject(HttpClient);
  private readonly clock = inject(Clock);
  /** L'adresse des ambiances : un invité de passage a la sienne. */
  readonly base = input('/api/wall/widgets');
  /** Null : elle a été supprimée. */
  readonly one = input.required<WallSceneView | null>();
  /** Ce qui vient de se passer : l'écran le dit, et relit son état. */
  readonly said = output<WallSaid>();

  protected readonly busy = signal(false);
  protected readonly look = computed(() => lookOf(this.one()?.icon ?? ''));
  /** Compté à partir de l'annonce : l'heure de la tablette peut être fausse. */
  private readonly until = linkedSignal(() => Date.now() + (this.one()?.backSeconds ?? 0) * 1000);
  protected readonly back = computed(() => !!this.one()?.backSeconds && this.until() > this.clock.now());

  protected readonly runLabel = (name: string) => t('Lancer « {{name}} »', { name });
  protected readonly backLabel = (name: string) => t('« {{name}} » : remettre comme avant', { name });

  protected async press({ index, id, name }: WallSceneView, undo: boolean): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    try {
      const { sent, missed } = await firstValueFrom(this.http.post<{ sent: boolean; missed: string[] }>(`${this.base()}/${index}/scene`, { scene: id, undo }));
      const what = undo ? t('« {{name}} » : comme avant', { name }) : name;
      const names = missed.join(', ');
      this.said.emit(missed.length ? { text: t('{{what}}, sauf : {{names}}', { what, names }), failed: true }
        : { text: sent ? t('Envoyé : {{what}}', { what }) : t("{{what}} : c'était déjà ainsi", { what }), failed: false });
    } catch (error) {
      this.said.emit({ text: t('{{order}} : {{reason}}', { order: name, reason: errorMessage(error) }), failed: true });
    } finally {
      this.busy.set(false);
    }
  }
}
