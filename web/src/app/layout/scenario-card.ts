import { TranslatePipe } from '@ngx-translate/core';
import { Component, computed, inject, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Assistant, ScenarioProposal } from '../core/assistant';
import { Catalog } from '../core/catalog';
import { errorMessage } from '../core/errors';
import { Rooms } from '../core/rooms';
import { Scenes } from '../core/scenes';
import { Names, missing, sentence } from '../core/scenarios';
import { Session } from '../core/session';
import { t } from '../core/translation';

/** Un scénario préparé par l'assistant : il n'existe que si la personne appuie ici. */
@Component({
  selector: 'kiwibi-scenario',
  imports: [TranslatePipe, RouterLink],
  host: { class: 'kb-proposal', role: 'group', '[attr.aria-label]': 'groupLabel()' },
  template: `
    @let card = proposal();
    <p class="small text-secondary mb-1"><i class="bi bi-diagram-2 me-1" aria-hidden="true"></i>{{ 'Scénario proposé' | translate }}</p>
    <p class="mb-1"><strong>{{ card.scenario.settings.name }}</strong></p>
    @if (broken()) {
      <p class="text-secondary mb-0">{{ "Un de ses appareils, une de ses commandes ou une personne à prévenir n'est plus disponible." | translate }}</p>
    } @else {
      <p class="mb-1 kb-sentence">{{ text() }}</p>
      @if (card.state === 'dismissed') {
        <p class="text-secondary mb-0">{{ 'Proposition écartée.' | translate }}</p>
      } @else if (card.state === 'accepted') {
        <p class="mb-0" role="status">{{ 'Scénario créé.' | translate }}&ngsp;<a routerLink="/automations">{{ 'Voir les automatismes' | translate }}</a></p>
      } @else {
        @if (card.devices[0]?.now) {
          <p class="mb-1"><i class="bi bi-exclamation-triangle me-1" aria-hidden="true"></i>{{ "C'est déjà le cas : il partira peu après sa création." | translate }}</p>
        }
        @if (error(); as message) {
          <p class="kb-alert mb-2" role="alert">{{ message }}</p>
        }
        @if (session.canManage()) {
          <div class="d-flex flex-wrap gap-2 mt-2">
            <button type="button" class="btn btn-sm btn-primary" [disabled]="busy()" (click)="create()">{{ 'Créer le scénario' | translate }}</button>
            <button type="button" class="btn btn-sm btn-plain" [disabled]="busy()" (click)="dismiss()">{{ 'Ignorer' | translate }}</button>
          </div>
        }
      }
    }
  `,
})
export class ScenarioCard {
  readonly proposal = input.required<ScenarioProposal>();

  private readonly assistant = inject(Assistant);
  private readonly catalog = inject(Catalog);
  private readonly rooms = inject(Rooms);
  private readonly scenes = inject(Scenes);
  protected readonly session = inject(Session);
  protected readonly groupLabel = computed(() => t('Scénario proposé : {{name}}', { name: this.proposal().scenario.settings.name }));
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  private readonly names: Names = {
    words: (id) => this.catalog.of(id),
    device: (id) => {
      const name = this.proposal().scenario.names[id];
      return name ? { name, elements: this.proposal().scenario.elements?.[id] } : undefined;
    },
    person: (id) => (id === this.session.profile()?.id ? t('moi') : this.proposal().scenario.people?.[id]),
    room: (target) => this.rooms.nameOf(target),
    scene: this.scenes.nameOf,
  };
  protected readonly broken = computed(() => missing(this.proposal().scenario.settings, this.names).length > 0);
  protected readonly text = computed(() => sentence(this.proposal().scenario.settings, this.names));

  protected create(): Promise<void> {
    return this.run(() => this.assistant.accept(this.proposal().id));
  }

  protected dismiss(): Promise<void> {
    return this.run(() => this.assistant.dismiss(this.proposal().id));
  }

  private async run(action: () => Promise<unknown>): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      await action();
    } catch (error) {
      this.error.set(errorMessage(error));
      await this.assistant.refresh(this.proposal().id).catch(() => undefined);   // déjà servie : la fiche le dit
    } finally {
      this.busy.set(false);
    }
  }
}
