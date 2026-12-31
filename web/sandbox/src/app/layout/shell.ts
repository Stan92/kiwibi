import { Component } from '@angular/core';
import { RouterLink, RouterOutlet } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { LanguagePicker } from '@kiwibi/shared/language-picker';
import { Logo } from '@kiwibi/shared/logo';
import { Wordmark } from '@kiwibi/shared/wordmark';

/** La barre du bac à sable, de la teinte des espaces d'essai : on ne la confond pas avec Kiwibi. */
@Component({
  selector: 'kiwibi-sandbox-shell',
  imports: [RouterLink, RouterOutlet, TranslatePipe, LanguagePicker, Logo, Wordmark],
  template: `
    <header class="kb-bar">
      <a routerLink="/" class="kb-home" [attr.aria-label]="'Bac à sable de Kiwibi, accueil' | translate">
        <kiwibi-logo /><kiwibi-wordmark /><span class="kb-sandbox-mark">{{ 'Bac à sable' | translate }}</span>
      </a>
      <span class="ms-auto"></span>
      <kiwibi-language-picker />
    </header>
    <main class="kb-sandbox-page">
      <router-outlet />
    </main>
  `,
})
export class Shell {}

