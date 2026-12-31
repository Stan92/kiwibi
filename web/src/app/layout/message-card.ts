import { Component, computed, inject, input, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { Assistant, MessageProposal } from '../core/assistant';
import { errorMessage } from '../core/errors';
import { t } from '../core/translation';

/** Un message pour le créateur de Kiwibi, préparé par l'assistant : la personne le relit, et l'envoie ici. */
@Component({
  selector: 'kiwibi-message',
  imports: [TranslatePipe],
  host: { class: 'kb-proposal', role: 'group', '[attr.aria-label]': 'groupLabel()' },
  template: `
    @let card = proposal();
    @let message = card.message;
    <p class="small text-secondary mb-1"><i class="bi bi-envelope me-1" aria-hidden="true"></i>{{ 'Message à {{name}}' | translate: { name: card.target } }}</p>
    <p class="mb-1 text-break"><strong>{{ message.subject }}</strong></p>
    <p class="mb-2 text-break kb-message-text">{{ message.text }}</p>
    @if (card.state === 'dismissed') {
      <p class="text-secondary mb-0">{{ 'Proposition écartée.' | translate }}</p>
    } @else if (card.state === 'accepted') {
      <p class="mb-0 text-break" role="status"><i class="bi bi-check-circle me-1" aria-hidden="true"></i>{{ 'Message envoyé. La réponse arrivera à {{email}}.' | translate: { email: message.email } }}</p>
    } @else {
      <p class="small text-secondary text-break mb-2">{{ 'Votre nom ({{name}}) et votre adresse ({{email}}) seront joints au message, pour la réponse.' | translate: { name: message.name, email: message.email } }}</p>
      @if (error(); as text) {
        <p class="kb-alert mb-2" role="alert">{{ text }}</p>
      }
      <div class="d-flex flex-wrap gap-2">
        <button type="button" class="btn btn-sm btn-primary" [disabled]="busy()" (click)="send()">{{ 'Envoyer' | translate }}</button>
        <button type="button" class="btn btn-sm btn-plain" [disabled]="busy()" (click)="dismiss()">{{ 'Ignorer' | translate }}</button>
      </div>
    }
  `,
  styles: '.kb-message-text { white-space: pre-line; }',
})
export class MessageCard {
  readonly proposal = input.required<MessageProposal>();

  private readonly assistant = inject(Assistant);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly groupLabel = computed(() => t('Message proposé : {{subject}}', { subject: this.proposal().message.subject }));

  protected send(): Promise<void> {
    return this.run(() => this.assistant.send(this.proposal().id));
  }

  protected dismiss(): Promise<void> {
    return this.run(() => this.assistant.dismiss(this.proposal().id));
  }

  private async run(action: () => Promise<void>): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      await action();
    } catch (error) {
      this.error.set(errorMessage(error));
      await this.assistant.refresh(this.proposal().id).catch(() => undefined);   // déjà envoyé d'un autre onglet : la fiche le dit
    } finally {
      this.busy.set(false);
    }
  }
}
