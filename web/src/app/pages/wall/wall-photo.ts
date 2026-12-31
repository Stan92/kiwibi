import { Component, input, output } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { dateTime } from '../../core/format';
import { privateImage } from '../../shared/private-image';

/** La dernière photo d'une caméra ; une nouvelle remplace l'ancienne dès qu'elle arrive (« at » change). */
@Component({
  selector: 'kiwibi-wall-photo',
  imports: [TranslatePipe],
  template: `
    @if (at(); as when) {
      @if (image.source(); as source) {
        <!-- Le bouton fait la même chose, au clavier aussi : toucher l'image est seulement plus naturel. -->
        <img
          class="kb-wall-photo" [class.kb-wall-touch]="live()" [src]="source" [alt]="'Dernière photo de {{name}}' | translate: { name: name() }"
          (click)="live() && watch.emit()"
        />
      } @else if (image.failed()) {
        <div class="kb-wall-metric">{{ 'Photo indisponible' | translate }}</div>
      }
      <div class="kb-wall-metric">{{ shownAt(when) }}</div>
    } @else {
      <div class="kb-wall-metric">{{ 'Aucune photo pour le moment.' | translate }}</div>
    }
    @if (live()) {
      <button type="button" class="btn btn-primary btn-lg kb-wall-watch" (click)="watch.emit()">
        <i class="bi bi-play-fill me-2" aria-hidden="true"></i>{{ 'Voir en direct' | translate }}
      </button>
    }
  `,
})
export class WallPhoto {
  readonly index = input.required<number>();
  readonly name = input.required<string>();
  readonly at = input<string | null>(null);
  /** La toucher montre le direct : permis, et la caméra est en ligne. */
  readonly live = input(false);
  readonly watch = output<void>();

  protected readonly image = privateImage(() => (this.at() ? `/api/wall/widgets/${this.index()}/photo?v=${encodeURIComponent(this.at()!)}` : undefined));
  protected readonly shownAt = dateTime;
}
