import { Component, OnInit, inject } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { AuthCard } from './auth-card';
import { Entry } from './entry';

/**
 * Ouverte par le bouton « Ouvrir Kiwibi » du bac à sable : le code donne au visiteur une session sur son espace
 * d'essai. Il ne sert qu'une fois et ne vit qu'une minute.
 */
@Component({
  imports: [AuthCard, TranslatePipe],
  template: `
    <kiwibi-auth-card [heading]="'Espace d\\'essai' | translate" [error]="error()">
      @if (!error()) {
        <p class="mb-0">{{ 'Ouverture de votre espace d\\'essai…' | translate }}</p>
      }
    </kiwibi-auth-card>
  `,
})
export class SandboxEntry extends Entry implements OnInit {
  private readonly code = inject(ActivatedRoute).snapshot.fragment ?? '';

  ngOnInit(): void {
    // Le code ne reste pas dans l'historique du navigateur.
    history.replaceState(null, '', location.pathname);
    void this.run(async () => {
      await this.session.enterSandbox(this.code);
      await this.router.navigateByUrl('/');
    });
  }
}
