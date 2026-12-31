import { Component } from '@angular/core';

/** L'animation derrière les pages d'entrée. L'image fixe suffit à qui limite les animations ou sa consommation. */
@Component({
  selector: 'kiwibi-entry-background',
  host: { 'aria-hidden': 'true' },
  template: `
    @if (animated) {
      <!-- Sans « muted » posé comme propriété, les navigateurs refusent de la démarrer seule. -->
      <video autoplay loop playsinline disablepictureinpicture tabindex="-1" [muted]="true" poster="entry/background.jpg">
        <source src="entry/background-small.mp4" type="video/mp4" media="(max-width: 767px)" />
        <source src="entry/background.mp4" type="video/mp4" />
      </video>
    }
  `,
  styles: `
    :host { position: fixed; inset: 0; z-index: -1; background: var(--kb-bar) url('/entry/background.jpg') center / cover; }
    video { display: block; width: 100%; height: 100%; object-fit: cover; }
  `,
})
export class EntryBackground {
  protected readonly animated = !matchMedia('(prefers-reduced-motion: reduce)').matches
    && !(navigator as { connection?: { saveData?: boolean } }).connection?.saveData;
}
