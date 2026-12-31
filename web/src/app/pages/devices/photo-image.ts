import { Component, input } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { privateImage } from '../../shared/private-image';

/** L'image d'une photo. */
@Component({
  selector: 'kiwibi-photo',
  imports: [TranslatePipe],
  host: { class: 'kb-photo' },
  template: `
    @if (image.source(); as source) {
      <img [src]="source" [alt]="description()" />
    } @else if (image.failed()) {
      <span class="small text-secondary">{{ 'Photo illisible' | translate }}</span>
    }
  `,
})
export class PhotoImage {
  readonly photo = input.required<string>();
  readonly description = input.required<string>();

  protected readonly image = privateImage(() => `/api/photos/${this.photo()}`);
}
