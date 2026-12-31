import { Component } from '@angular/core';

/** Le mot « kiwibi », dessiné pour la marque : les points des « i » sont des graines du logo. */
@Component({
  selector: 'kiwibi-wordmark',
  template: `
    <svg viewBox="0 0 162 54" role="img" aria-label="Kiwibi">
      <path d="M4 6V50M23 22L5 38M11.5 32.5L24 50" />
      <path d="M36 22V50" />
      <path d="M50 22V39.5a9.75 10.5 0 0 0 19.5 0V24M69.5 39.5a9.75 10.5 0 0 0 19.5 0V22" />
      <path d="M102 22V50" />
      <path d="M117 6V50" />
      <circle cx="131" cy="36" r="14" />
      <path d="M158 22V50" />
      @for (seed of seeds; track seed.x) {
        <ellipse class="seed" cy="9.5" rx="4.9" ry="3" [attr.cx]="seed.x" [attr.transform]="'rotate(' + seed.angle + ' ' + seed.x + ' 9.5)'" />
      }
    </svg>
  `,
  styles: `
    :host { display: inline-flex; }
    svg { height: 1.875rem; width: auto; fill: none; stroke: currentColor; stroke-width: 5.4; stroke-linecap: round; stroke-linejoin: round; }
    .seed { fill: var(--kb-signal); stroke: none; }
  `,
})
export class Wordmark {
  /** Ouvertes en éventail. */
  protected readonly seeds = [{ x: 36, angle: -125 }, { x: 102, angle: -90 }, { x: 158, angle: -55 }];
}
