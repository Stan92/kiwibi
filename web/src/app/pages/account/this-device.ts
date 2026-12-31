import { Component, inject } from '@angular/core';
import { Install } from '../../core/install';
import { Push } from '../../core/push';
import { Outcome, Sending } from './sending';
import { t } from '../../core/translation';
import { TranslatePipe } from '@ngx-translate/core';

/** Installer Kiwibi sur cet appareil, et y recevoir les alertes même quand il est fermé. */
@Component({
  selector: 'kiwibi-this-device',
  imports: [Outcome, TranslatePipe],
  host: { class: 'card', role: 'region', 'aria-labelledby': 'this-device-title' },
  template: `
    <div class="card-header kb-head"><h2 class="h3 mb-0" id="this-device-title">{{ 'Cet appareil' | translate }}</h2></div>
    <div class="card-body pt-0">
      <h3 class="h6">{{ 'Application' | translate }}</h3>
      @if (install.installed()) {
        <p><span class="kb-state">{{ 'Installée' | translate }}</span></p>
      } @else if (install.available()) {
        <p>{{ "Kiwibi s'ouvre alors depuis l'écran d'accueil, en plein écran, sans passer par le navigateur." | translate }}</p>
        <button type="button" class="btn btn-primary mb-3" (click)="install.install()">
          <i class="bi bi-download me-2" aria-hidden="true"></i>{{ 'Installer Kiwibi' | translate }}
        </button>
      } @else if (install.apple) {
        <p>
          {{ 'Pour installer Kiwibi : dans Safari, touchez « Partager »' | translate }} <i class="bi bi-box-arrow-up" aria-hidden="true"></i>{{ ", puis « Sur l'écran d'accueil ». Sur les iPhone récents, « Partager » se trouve derrière les trois points, en bas de l'écran." | translate }}
        </p>
      } @else {
        <p>{{ "Pour installer Kiwibi, cherchez « Installer » ou « Ajouter à l'écran d'accueil » dans le menu de votre navigateur." | translate }}</p>
      }

      <h3 class="h6">{{ 'Notifications' | translate }}</h3>
      @if (!push.supported) {
        <p class="mb-0">
          @if (install.apple && !install.installed()) {
            {{ "Sur iPhone et iPad, les notifications demandent d'abord d'installer Kiwibi sur l'écran d'accueil." | translate }}
          } @else {
            {{ 'Ce navigateur ne sait pas recevoir de notifications.' | translate }}
          }
        </p>
      } @else {
        <p><span class="kb-state" [class.off]="!push.active()">@if (push.active()) { {{ 'Activées' | translate }} } @else { {{ 'Désactivées' | translate }} }</span></p>
        @if (push.active()) {
          <p>{{ "Les alertes arrivent sur cet appareil, même quand Kiwibi est fermé. Vos heures calmes s'appliquent aussi." | translate }}</p>
        } @else if (push.blocked()) {
          <p>{{ 'Les notifications de Kiwibi sont bloquées sur cet appareil. Autorisez-les dans les réglages du navigateur, puis revenez ici.' | translate }}</p>
        } @else {
          <p>{{ 'Recevez les alertes sur cet appareil, même quand Kiwibi est fermé. Votre navigateur vous demandera son accord.' | translate }}</p>
        }
        <kiwibi-outcome [error]="sending.error()" [done]="sending.done()" />
        <div class="d-flex flex-wrap gap-2">
          @if (push.active()) {
            <button type="button" class="btn btn-primary" [disabled]="sending.busy()" (click)="test()">{{ 'Envoyer un essai' | translate }}</button>
            <button type="button" class="btn btn-plain" [disabled]="sending.busy()" (click)="disable()">{{ 'Désactiver' | translate }}</button>
          } @else if (!push.blocked()) {
            <button type="button" class="btn btn-primary" [disabled]="sending.busy()" (click)="enable()">
              <i class="bi bi-bell me-2" aria-hidden="true"></i>{{ 'Activer les notifications' | translate }}
            </button>
          }
        </div>
      }
    </div>
  `,
})
export class ThisDevice {
  protected readonly install = inject(Install);
  protected readonly push = inject(Push);
  protected readonly sending = new Sending();

  protected enable(): Promise<void> {
    return this.sending.run(() => this.push.enable(), t('Notifications activées sur cet appareil.'));
  }

  protected disable(): Promise<void> {
    return this.sending.run(() => this.push.disable(), t('Notifications désactivées sur cet appareil.'));
  }

  protected test(): Promise<void> {
    return this.sending.run(() => this.push.test(), t('Essai envoyé : la notification arrive dans un instant.'));
  }
}
