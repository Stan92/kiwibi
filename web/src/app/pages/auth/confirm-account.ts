import { Component, inject } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { AuthCard } from './auth-card';
import { Entry } from './entry';

/**
 * Ouverte par le lien de l'e-mail d'inscription. Il faut appuyer sur le bouton : certaines messageries ouvrent
 * d'elles-mêmes les liens pour les vérifier.
 */
@Component({
  imports: [RouterLink, AuthCard, TranslatePipe],
  template: `
    <kiwibi-auth-card [heading]="'Terminer votre inscription' | translate" [error]="error()">
      <p>{{ 'Confirmez que cette adresse e-mail est bien la vôtre : votre compte Kiwibi sera alors prêt.' | translate }}</p>
      <button type="button" class="btn btn-primary w-100" [disabled]="busy()" (click)="confirm()">{{ 'Confirmer mon adresse' | translate }}</button>
      @if (error()) {
        <p class="text-center mt-3 mb-0"><a routerLink="/register">{{ "S'inscrire de nouveau" | translate }}</a></p>
      }
    </kiwibi-auth-card>
  `,
})
export class ConfirmAccount extends Entry {
  private readonly token = inject(ActivatedRoute).snapshot.fragment ?? '';

  protected confirm(): Promise<void> {
    return this.run(async () => {
      await this.session.confirmSignUp(this.token);
      await this.router.navigateByUrl('/');
    });
  }
}
