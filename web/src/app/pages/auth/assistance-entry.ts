import { Component, OnInit, inject } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { AuthCard } from './auth-card';
import { Entry } from './entry';

/**
 * Ouverte par l'administration, dans le navigateur du collaborateur : le code du ticket donne une session
 * d'assistance sur le compte du client. Il ne sert qu'une fois et ne vit que deux minutes.
 */
@Component({
  imports: [AuthCard, TranslatePipe],
  template: `
    <kiwibi-auth-card [heading]="'Assistance Kiwibi' | translate" [error]="error()">
      @if (!error()) {
        <p class="mb-0">{{ 'Ouverture du compte du client…' | translate }}</p>
      }
    </kiwibi-auth-card>
  `,
})
export class AssistanceEntry extends Entry implements OnInit {
  private readonly code = inject(ActivatedRoute).snapshot.fragment ?? '';

  ngOnInit(): void {
    // Le code ne reste pas dans l'historique du navigateur.
    history.replaceState(null, '', location.pathname);
    void this.run(async () => {
      await this.session.enterAssistance(this.code);
      await this.router.navigateByUrl('/');
    });
  }
}
