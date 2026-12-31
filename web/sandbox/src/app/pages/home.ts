import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { errorMessage } from '@kiwibi/core/errors';
import { Space } from '../core/space';

/**
 * L'accueil : ce qu'on peut faire ici, la durée de l'espace dite avant de l'ouvrir, et l'adresse e-mail où recevoir
 * le lien d'entrée.
 */
@Component({
  imports: [FormsModule, RouterLink, TranslatePipe],
  template: `
    <section class="kb-sandbox-hero">
      <h1>{{ 'Essayez Kiwibi, sans carte ni inscription' | translate }}</h1>
      <p class="lead">{{ "Ouvrez un espace d'essai : quatre cartes virtuelles y vivent comme de vraies cartes. Elles envoient leurs mesures et leurs événements à Kiwibi, et obéissent aux commandes que vous leur envoyez." | translate }}</p>
    </section>

    <div class="kb-sandbox-columns">
      <section class="card" aria-labelledby="cards-title">
        <div class="card-header kb-head"><h2 class="h3 mb-0" id="cards-title">{{ 'Dans votre espace' | translate }}</h2></div>
        <ul class="card-body pt-0 kb-sandbox-list">
          <li><i class="bi bi-display" aria-hidden="true"></i>{{ 'Un compagnon de salon : température, humidité, qualité de l\\'air, messages et dessins.' | translate }}</li>
          <li><i class="bi bi-smartwatch" aria-hidden="true"></i>{{ 'Une montre : radio, réveils, cadran et luminosité.' | translate }}</li>
          <li><i class="bi bi-camera-video" aria-hidden="true"></i>{{ 'Une caméra : mouvements, personnes détectées et photos.' | translate }}</li>
          <li><i class="bi bi-lightbulb" aria-hidden="true"></i>{{ 'Une passerelle d\\'ampoules : allumer, éteindre, changer la couleur.' | translate }}</li>
          <li><i class="bi bi-bell" aria-hidden="true"></i>{{ 'Des alertes, une programmation, un scénario et des favoris déjà prêts.' | translate }}</li>
        </ul>
      </section>

      <section class="card" aria-labelledby="open-title">
        <div class="card-header kb-head"><h2 class="h3 mb-0" id="open-title">{{ 'Ouvrir un espace d\\'essai' | translate }}</h2></div>
        <div class="card-body pt-0">
          @if (space.current()) {
            <p>{{ 'Votre espace d\\'essai est ouvert dans ce navigateur.' | translate }}</p>
            <a routerLink="/space" class="btn btn-primary">{{ 'Aller à mon espace' | translate }}</a>
          } @else if (sentTo(); as address) {
            <p role="status">
              <i class="bi bi-envelope-check me-2" aria-hidden="true"></i>{{ 'Un lien vient de partir à {{address}}. Il vaut 30 minutes : ouvrez-le pour entrer dans votre espace.' | translate: { address } }}
            </p>
            <button type="button" class="btn btn-plain" (click)="sentTo.set(null)">{{ 'Changer d\\'adresse' | translate }}</button>
          } @else {
            <p class="kb-alert kb-trial">
              <i class="bi bi-hourglass-split" aria-hidden="true"></i>
              <span>{{ "Votre espace dure 24 heures. Il sera ensuite effacé automatiquement, avec tout ce qu'il contient. Vous pouvez aussi l'effacer vous-même à tout moment." | translate }}</span>
            </p>
            <form (ngSubmit)="send()">
              <label class="form-label" for="email">{{ 'Votre adresse e-mail' | translate }}</label>
              <input
                id="email" name="email" type="email" class="form-control mb-2" autocomplete="email" required
                [(ngModel)]="email" [disabled]="busy()"
              />
              <p class="form-text mt-0">{{ "Elle ne sert qu'à vous envoyer le lien d'entrée, et à vous rendre votre espace si vous revenez. Elle part avec lui." | translate }}</p>
              @if (error(); as message) {
                <p class="text-danger" role="alert">{{ message }}</p>
              }
              <button type="submit" class="btn btn-primary" [disabled]="busy()">
                <i class="bi bi-box-arrow-in-right me-2" aria-hidden="true"></i>{{ 'Recevoir mon lien' | translate }}
              </button>
            </form>
          }
        </div>
      </section>
    </div>
  `,
})
export class Home implements OnInit {
  protected readonly space = inject(Space);
  private readonly router = inject(Router);

  protected email = '';
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly sentTo = signal<string | null>(null);

  ngOnInit(): void {
    if (this.space.current() === undefined) void this.space.load().catch(() => null);
  }

  protected async send(): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      const sent = await this.space.entry(this.email);
      // Sans e-mails réglés (PC, essais), le lien est rendu ici : on le suit tout de suite.
      if (sent.link) await this.router.navigateByUrl(sent.link);
      else this.sentTo.set(this.email.trim());
    } catch (error) {
      this.error.set(errorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }
}
