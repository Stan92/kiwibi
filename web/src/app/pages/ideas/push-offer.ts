import { Component, inject } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { Push } from '../../core/push';
import { t } from '../../core/translation';
import { Outcome, Sending } from '../account/sending';

/** Une alerte ne sert à rien si le téléphone reste muet : propose d'y activer les notifications. */
@Component({
  selector: 'kiwibi-push-offer',
  imports: [Outcome, TranslatePipe],
  template: `
    @if (push.supported && (!push.active() || sending.done())) {
      <kiwibi-outcome [error]="sending.error()" [done]="sending.done()" />
      @if (!push.active()) {
        <div class="kb-sun align-items-center">
          <i class="bi bi-phone" aria-hidden="true"></i>
          @if (push.blocked()) {
            <span>{{ 'Les notifications de Kiwibi sont bloquées sur cet appareil. Autorisez-les dans les réglages du navigateur, puis revenez ici.' | translate }}</span>
          } @else {
            <span class="flex-grow-1">{{ 'Cet appareil ne reçoit pas encore les notifications.' | translate }}</span>
            <button type="button" class="btn btn-plain" [disabled]="sending.busy()" (click)="enable()">{{ 'Les activer' | translate }}</button>
          }
        </div>
      }
    }
  `,
})
export class PushOffer {
  protected readonly push = inject(Push);
  protected readonly sending = new Sending();

  protected enable(): Promise<void> {
    return this.sending.run(() => this.push.enable(), t('Notifications activées sur cet appareil.'));
  }
}
