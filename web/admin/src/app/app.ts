import { Component, inject } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { Theme } from '@kiwibi/core/theme';

@Component({
  selector: 'kiwibi-root',
  imports: [RouterOutlet],
  template: '<router-outlet />',
})
export class App {
  // Le thème s'applique dès l'ouverture, page de connexion comprise.
  protected readonly theme = inject(Theme);
}
