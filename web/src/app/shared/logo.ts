import { Component, input } from '@angular/core';

/** Le repère Kiwibi : des graines autour d'un cœur allumé. Ses couleurs suivent la charte. */
@Component({
  selector: 'kiwibi-logo',
  template: `
    <svg viewBox="0 0 64 64" [attr.width]="size()" [attr.height]="size()" aria-hidden="true">
      <path class="pin" d="M32 61C27 53 8 43 8 27A24 24 0 0 1 56 27C56 43 37 53 32 61Z" />
      @for (angle of seeds; track angle) {
        <ellipse class="seed" cx="46" cy="27" rx="4.6" ry="2.5" [attr.transform]="'rotate(' + angle + ' 32 27)'" />
      }
      <circle class="core" cx="32" cy="27" r="5.5" />
    </svg>
  `,
  styles: `
    :host { display: inline-flex; }
    .pin { fill: var(--kb-logo); stroke: var(--kb-logo); stroke-width: 2; stroke-linejoin: round; }
    .seed { fill: var(--kb-logo-cut); }
    .core { fill: var(--kb-signal); }
  `,
})
export class Logo {
  readonly size = input(36);
  protected readonly seeds = [30, 90, 150, 210, 270, 330];
}
