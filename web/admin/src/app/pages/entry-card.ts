import { Component, input } from '@angular/core';
import { LanguagePicker } from '@kiwibi/shared/language-picker';
import { Logo } from '@kiwibi/shared/logo';
import { Wordmark } from '@kiwibi/shared/wordmark';
import { TranslatePipe } from '@ngx-translate/core';

/** La carte au centre des pages d'entrée de l'administration. */
@Component({
  selector: 'kiwibi-entry-card',
  imports: [LanguagePicker, Logo, TranslatePipe, Wordmark],
  template: `
    <main class="kb-entry">
      <div class="card">
        <div class="kb-entry-top"><kiwibi-logo [size]="44" /><kiwibi-wordmark /><span class="kb-admin-mark">{{ 'Administration' | translate }}</span><kiwibi-language-picker /></div>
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
export class EntryCard {
  readonly heading = input.required<string>();
  readonly error = input<string | null>(null);
}
