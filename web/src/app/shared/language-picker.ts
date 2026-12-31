import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { BsDropdownModule } from 'ngx-bootstrap/dropdown';
import { errorMessage } from '../core/errors';
import { Language, languages, pageLanguage, pickBeforeSignIn, switchLanguage } from '../core/language';
import { Flag } from './flag';
import { SIGNED_IN } from './signed-in';
import { t } from '../core/translation';

/**
 * Le choix de la langue, par son drapeau. La page passe aussitôt dans la langue choisie, sans recharger ;
 * une personne connectée la garde aussi dans son compte (e-mails, notifications, autres appareils).
 */
@Component({
  selector: 'kiwibi-language-picker',
  imports: [BsDropdownModule, Flag],
  template: `
    <div dropdown placement="bottom right" class="kb-language">
      <button
        dropdownToggle type="button" class="btn"
        [attr.aria-label]="label()" [title]="label()" [disabled]="busy()"
      >
        <kiwibi-flag [language]="current()" />
      </button>
      <ul *dropdownMenu class="dropdown-menu dropdown-menu-end" role="menu">
        @for (choice of languages; track choice.code) {
          <li role="none">
            <button
              type="button" class="dropdown-item" role="menuitemradio" [attr.lang]="choice.code"
              [attr.aria-checked]="choice.code === current()" (click)="choose(choice.code)"
            >
              <kiwibi-flag [language]="choice.code" />{{ choice.name }}
              @if (choice.code === current()) {
                <i class="bi bi-check-lg ms-auto" aria-hidden="true"></i>
              }
            </button>
          </li>
        }
      </ul>
    </div>
    @if (error(); as message) {
      <span class="visually-hidden" role="alert">{{ message }}</span>
    }
  `,
})
export class LanguagePicker {
  private readonly http = inject(HttpClient);
  /** Kiwibi et l'administration ont chacune la leur ; les deux gardent la langue par PUT /api/me/language. */
  private readonly signedIn = inject(SIGNED_IN, { optional: true });

  protected readonly languages = languages;
  protected readonly current = pageLanguage;
  protected readonly label = computed(() => t('Langue'));
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  protected async choose(code: Language): Promise<void> {
    if (code === this.current()) return;
    this.busy.set(true);
    try {
      if (this.signedIn?.()) {
        await firstValueFrom(this.http.put('/api/me/language', { language: code }));
        await switchLanguage(code);
      } else await pickBeforeSignIn(code);
      this.busy.set(false);
    } catch (error) {
      this.error.set(errorMessage(error));
      this.busy.set(false);
    }
  }
}
