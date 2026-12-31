import { Component, input } from '@angular/core';
import { Announcement } from '../../shared/announcement';
import { LanguagePicker } from '../../shared/language-picker';
import { Logo } from '../../shared/logo';
import { Wordmark } from '../../shared/wordmark';
import { EntryBackground } from './entry-background';

/** La carte au centre des pages d'entrée : connexion, inscription, invitation. */
@Component({
  selector: 'kiwibi-auth-card',
  imports: [Announcement, EntryBackground, LanguagePicker, Logo, Wordmark],
  template: `
    <kiwibi-entry-background />
    <main class="kb-entry">
      <kiwibi-announcement [framed]="true" />
      <div class="card">
        <div class="kb-entry-top"><kiwibi-logo [size]="44" /><kiwibi-wordmark /><kiwibi-language-picker /></div>
        <div class="card-body">
          <h1 class="h2 mb-3">{{ heading() }}</h1>
          <ng-content />
          @if (error(); as message) {
            <div class="kb-alert mt-3" role="alert">
              <i class="bi bi-exclamation-triangle" aria-hidden="true"></i>{{ message }}
            </div>
          }
        </div>
      </div>
    </main>
  `,
})
export class AuthCard {
  readonly heading = input.required<string>();
  readonly error = input<string | null>(null);
}
