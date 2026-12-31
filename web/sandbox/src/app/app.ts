import { Component, inject } from '@angular/core';
import { Theme } from '@kiwibi/core/theme';
import { Shell } from './layout/shell';

@Component({
  selector: 'kiwibi-root',
  imports: [Shell],
  template: '<kiwibi-sandbox-shell />',
})
export class App {
  // Clair ou sombre comme l'appareil du visiteur.
  protected readonly theme = inject(Theme);
}

