import { HttpClient } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { AuthCard } from './auth-card';
import { Entry } from './entry';

/**
 * Ouverte par le lien envoyé à la nouvelle adresse. Il faut appuyer sur le bouton : certaines messageries ouvrent
 * d'elles-mêmes les liens pour les vérifier.
 */
@Component({
  imports: [RouterLink, AuthCard, TranslatePipe],
  template: `
    <kiwibi-auth-card [heading]="'Votre adresse e-mail' | translate" [error]="error()">
      @if (done()) {
        <p role="status">{{ "C'est fait : connectez-vous désormais avec cette nouvelle adresse." | translate }}</p>
        <a class="btn btn-primary w-100" routerLink="/">{{ 'Continuer' | translate }}</a>
      } @else {
        <p>{{ "Confirmez que cette adresse est bien la vôtre. Elle remplacera l'ancienne pour vous connecter à Kiwibi." | translate }}</p>
        <button type="button" class="btn btn-primary w-100" [disabled]="busy()" (click)="confirm()">{{ 'Confirmer mon adresse' | translate }}</button>
      }
    </kiwibi-auth-card>
  `,
})
export class ConfirmEmail extends Entry {
  private readonly http = inject(HttpClient);
  private readonly token = inject(ActivatedRoute).snapshot.fragment ?? '';
  protected readonly done = signal(false);

  protected confirm(): Promise<void> {
    return this.run(async () => {
      await firstValueFrom(this.http.post('/api/auth/email/confirm', { token: this.token }));
      this.done.set(true);
      if (this.session.signedIn()) await this.session.reload();
    });
  }
}
