import { Component, inject } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { Theme } from './core/theme';

@Component({
  imports: [RouterOutlet],
  selector: 'kiwibi-root',
  template: '<router-outlet />',
})
export class App {
  // Créé dès le départ : la page de connexion suit aussi le thème.
  protected readonly theme = inject(Theme);
}
