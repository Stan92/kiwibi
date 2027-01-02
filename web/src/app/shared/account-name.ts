import { Component, input } from '@angular/core';

/**
 * À poser juste avant un mot de passe redemandé : il dit au navigateur de quel compte il s'agit. Sans lui, Chrome
 * prend le champ de texte précédent pour l'identifiant, même avec `autocomplete="off"`, et y écrit l'adresse e-mail.
 */
@Component({
  selector: 'kiwibi-account-name',
  template: `<input type="text" hidden autocomplete="username" [value]="email() ?? ''" />`,
})
export class AccountName {
  readonly email = input.required<string | null | undefined>();
}
