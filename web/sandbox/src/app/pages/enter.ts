import { Component, OnInit, inject, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { errorMessage } from '@kiwibi/core/errors';
import { Space } from '../core/space';

/** Ouverte par le lien de l'e-mail : ouvre l'espace (ou retrouve celui de cette adresse), puis y mène. */
@Component({
  imports: [RouterLink, TranslatePipe],
  template: `
    <section class="card kb-sandbox-narrow" aria-labelledby="enter-title">
      <div class="card-header kb-head"><h1 class="h3 mb-0" id="enter-title">{{ 'Espace d\\'essai' | translate }}</h1></div>
      <div class="card-body pt-0">
        @if (error(); as message) {
          <p class="text-danger" role="alert">{{ message }}</p>
          <a routerLink="/" class="btn btn-primary">{{ 'Demander un nouveau lien' | translate }}</a>
        } @else {
          <p class="mb-0" role="status">{{ 'Préparation de votre espace et de ses cartes…' | translate }}</p>
        }
      </div>
    </section>
  `,
})
export class Enter implements OnInit {
  private readonly space = inject(Space);
  private readonly router = inject(Router);
  private readonly token = inject(ActivatedRoute).snapshot.fragment ?? '';
  protected readonly error = signal<string | null>(null);

  async ngOnInit(): Promise<void> {
    // Le lien ne reste pas dans l'historique du navigateur.
    history.replaceState(null, '', location.pathname);
    try {
      await this.space.enter(this.token);
      await this.router.navigateByUrl('/space', { replaceUrl: true });
    } catch (error) {
      this.error.set(errorMessage(error));
    }
  }
}
