import { Component, input } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';

/** Quelle marche à suivre montrer : celle de la tablette qui lit la page, ou les deux (dans Kiwibi). */
export type InstallSteps = 'apple' | 'other' | 'all';

/**
 * Comment installer l'écran mural sur l'écran d'accueil d'une tablette : il s'ouvre alors sans barre ni bouton pour
 * quitter le plein écran. Sur iPad, une application installée ne partage pas sa connexion avec Safari : le code se tape
 * dans l'écran installé.
 */
@Component({
  selector: 'kiwibi-wall-install',
  imports: [TranslatePipe],
  template: `
    @if (steps() !== 'other') {
      <section class="kb-install-steps">
        <h3 class="h6"><i class="bi bi-apple me-1" aria-hidden="true"></i>{{ 'iPad ou iPhone (Safari)' | translate }}</h3>
        <ol>
          <li>{{ 'Ouvrez Safari à l’adresse {{address}}' | translate: { address: address() } }}</li>
          <li>{{ 'Touchez « Partager » (le carré avec une flèche, parfois derrière « ⋯ »), puis « Sur l’écran d’accueil » et « Ajouter ».' | translate }}</li>
          <li>{{ 'Ouvrez l’icône « Écran mural » qui vient d’apparaître.' | translate }}</li>
          <li>{{ 'Tapez le code de l’écran dans cette icône, pas dans Safari : la liaison faite dans Safari ne passe pas à l’icône.' | translate }}</li>
        </ol>
      </section>
    }
    @if (steps() !== 'apple') {
      <section class="kb-install-steps">
        <h3 class="h6"><i class="bi bi-android2 me-1" aria-hidden="true"></i>{{ 'Android ou autre tablette (Chrome, Edge)' | translate }}</h3>
        <ol>
          <li>{{ 'Scannez le QR code avec l’appareil photo, ou ouvrez {{address}} et tapez le code.' | translate: { address: address() } }}</li>
          <li>{{ 'Dans le menu « ⋮ », choisissez « Installer l’application » ou « Ajouter à l’écran d’accueil ».' | translate }}</li>
          <li>{{ 'Ouvrez l’icône « Écran mural » : elle est déjà reliée.' | translate }}</li>
        </ol>
      </section>
    }
    <section class="kb-install-steps">
      <h3 class="h6"><i class="bi bi-lock me-1" aria-hidden="true"></i>{{ 'Pour finir' | translate }}</h3>
      <ul>
        <li>{{ 'Réglez la mise en veille de la tablette sur « Jamais ».' | translate }}</li>
        @if (steps() !== 'other') {
          <li>{{ 'iPad : Réglages → Accessibilité → Accès guidé, pour garder la tablette sur l’écran mural.' | translate }}</li>
        }
        @if (steps() !== 'apple') {
          <li>{{ 'Android : Réglages → Sécurité → Épingler l’application, pour la même chose.' | translate }}</li>
        }
      </ul>
    </section>
  `,
})
export class WallInstall {
  readonly steps = input<InstallSteps>('all');
  readonly address = input.required<string>();
}
