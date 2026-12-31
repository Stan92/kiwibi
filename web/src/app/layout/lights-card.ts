import { Component, computed, inject, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { Assistant, CommandProposal } from '../core/assistant';
import { errorMessage } from '../core/errors';
import { dateTime } from '../core/format';
import { lightsIcon, lightsText } from '../core/scenarios';
import { timetableText } from '../core/schedules';
import { Session } from '../core/session';
import { t } from '../core/translation';

/** Les lumières d'une pièce à programmer, préparées par l'assistant : rien ne l'est si la personne n'appuie pas ici. */
@Component({
  selector: 'kiwibi-lights',
  imports: [RouterLink, TranslatePipe],
  host: { class: 'kb-proposal', role: 'group', '[attr.aria-label]': 'groupLabel()' },
  template: `
    @let card = proposal();
    @let command = card.command;
    <p class="small text-secondary mb-1"><i class="bi bi-clock me-1" aria-hidden="true"></i>{{ 'Commande à programmer' | translate }}</p>
    <p class="mb-1"><i class="bi me-1" [class]="lightsIcon(command.data)" aria-hidden="true"></i><strong class="text-break">{{ name() }}</strong></p>
    <p class="mb-1">{{ timetableText(command.when!) }}</p>
    @if (card.target === null) {
      <p class="text-secondary mb-0">{{ "Cette pièce n'existe plus." | translate }}</p>
    } @else if (card.state === 'dismissed') {
      <p class="text-secondary mb-0">{{ 'Proposition écartée.' | translate }}</p>
    } @else if (card.state === 'accepted') {
      <p class="mb-0" role="status">{{ 'Commande programmée.' | translate }}&ngsp;<a routerLink="/automations" [queryParams]="{ tab: 'schedules' }">{{ 'Voir les automatismes' | translate }}</a></p>
    } @else if (command.expired) {
      <p class="text-secondary mb-0">{{ 'Cette date est passée : refaites votre demande.' | translate }}</p>
    } @else {
      <p class="mb-1">{{ now() }}</p>
      <p class="mb-1">
        {{ command.upcoming.length > 1 ? ('Prochaines fois :' | translate) : ('Elle partira le' | translate) }}&ngsp;
        @for (at of command.upcoming; track at; let last = $last) {
          <span class="text-nowrap">{{ dateTime(at) }}</span>{{ last ? '.' : ', ' }}
        }
      </p>
      @if (error(); as message) {
        <p class="kb-alert mb-2" role="alert">{{ message }}</p>
      }
      @if (session.canManage()) {
        <div class="d-flex flex-wrap gap-2 mt-2">
          <button type="button" class="btn btn-sm btn-primary" [disabled]="busy()" (click)="run(true)">{{ 'Programmer' | translate }}</button>
          <button type="button" class="btn btn-sm btn-plain" [disabled]="busy()" (click)="run(false)">{{ 'Ignorer' | translate }}</button>
        </div>
      }
    }
  `,
})
export class LightsCard {
  readonly proposal = input.required<CommandProposal>();

  private readonly assistant = inject(Assistant);
  protected readonly session = inject(Session);
  protected readonly dateTime = dateTime;
  protected readonly timetableText = timetableText;
  protected readonly lightsIcon = lightsIcon;
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly name = computed(() => {
    const { command, target } = this.proposal();
    return target ? lightsText(command.data, target) : command.title;
  });
  protected readonly groupLabel = computed(() => t('{{heading}} : {{title}}', { heading: t('Commande à programmer'), title: this.name() }));
  protected readonly now = computed(() => {
    const names = this.proposal().command.lights ?? [];
    return names.length ? t("Aujourd'hui : {{names}}.", { names: names.join(', ') }) : t("Aucune lumière aujourd'hui");
  });

  protected async run(accept: boolean): Promise<void> {
    const { id } = this.proposal();
    this.busy.set(true);
    this.error.set(null);
    try {
      await (accept ? this.assistant.accept(id) : this.assistant.dismiss(id));
    } catch (error) {
      this.error.set(errorMessage(error));
      await this.assistant.refresh(id).catch(() => undefined);   // déjà servie, date passée : la fiche le dit
    } finally {
      this.busy.set(false);
    }
  }
}
