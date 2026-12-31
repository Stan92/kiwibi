import { Component, computed, inject, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { Assistant, CommandProposal } from '../core/assistant';
import { errorMessage } from '../core/errors';
import { dateTime } from '../core/format';
import { locale } from '../core/locale';
import { sceneIcon } from '../core/scenarios';
import { Scenes, lookOf } from '../core/scenes';
import { timetableText } from '../core/schedules';
import { Session } from '../core/session';
import { t } from '../core/translation';
import { Dialogs } from '../shared/dialogs';

/** Une ambiance à lancer, tout de suite ou à une heure, préparée par l'assistant : rien ne part si la personne n'appuie pas ici. */
@Component({
  selector: 'kiwibi-scene-card',
  imports: [RouterLink, TranslatePipe],
  host: { class: 'kb-proposal', role: 'group', '[attr.aria-label]': 'groupLabel()' },
  template: `
    @let card = proposal();
    @let command = card.command;
    <p class="small text-secondary mb-1"><i class="bi me-1" [class]="command.when ? 'bi-clock' : sceneIcon" aria-hidden="true"></i>{{ heading() }}</p>
    <p class="mb-1"><i class="bi me-1" [class]="icon()" aria-hidden="true"></i><strong class="text-break">{{ card.target ?? command.title }}</strong></p>
    @if (command.when; as when) { <p class="mb-1">{{ timetableText(when) }}</p> }
    @if (card.target === null) {
      <p class="text-secondary mb-0">{{ "Cette ambiance n'existe plus." | translate }}</p>
    } @else if (card.state === 'dismissed') {
      <p class="text-secondary mb-0">{{ 'Proposition écartée.' | translate }}</p>
    } @else if (card.state === 'accepted') {
      @if (command.when) {
        <p class="mb-0" role="status">{{ 'Ambiance programmée.' | translate }}&ngsp;<a routerLink="/automations" [queryParams]="{ tab: 'schedules' }">{{ 'Voir les automatismes' | translate }}</a></p>
      } @else {
        <p class="mb-0" role="status">{{ 'Ambiance lancée.' | translate }}&ngsp;<a routerLink="/dashboard">{{ "Voir l'accueil" | translate }}</a></p>
      }
    } @else if (command.expired) {
      <p class="text-secondary mb-0">{{ command.when ? ('Cette date est passée : refaites votre demande.' | translate) : ('Cette fiche est trop ancienne : refaites votre demande.' | translate) }}</p>
    } @else {
      @if (command.when) {
        <p class="mb-1">
          {{ command.upcoming.length > 1 ? ('Prochaines fois :' | translate) : ('Elle partira le' | translate) }}&ngsp;
          @for (at of command.upcoming; track at; let last = $last) {
            <span class="text-nowrap">{{ dateTime(at) }}</span>{{ last ? '.' : ', ' }}
          }
        </p>
      } @else {
        <p class="mb-1">{{ changes() }}</p>
        @if (missed(); as text) {
          <p class="mb-1"><i class="bi bi-exclamation-triangle me-1" aria-hidden="true"></i>{{ text }}</p>
        }
      }
      @if (error(); as message) {
        <p class="kb-alert mb-2" role="alert">{{ message }}</p>
      }
      @if (session.canManage()) {
        <div class="d-flex flex-wrap gap-2 mt-2">
          <button type="button" class="btn btn-sm btn-primary" [disabled]="busy()" (click)="accept()">{{ command.when ? ('Programmer' | translate) : ("Lancer l'ambiance" | translate) }}</button>
          <button type="button" class="btn btn-sm btn-plain" [disabled]="busy()" (click)="dismiss()">{{ 'Ignorer' | translate }}</button>
        </div>
      }
    }
  `,
})
export class SceneCard {
  readonly proposal = input.required<CommandProposal>();

  private readonly assistant = inject(Assistant);
  private readonly dialogs = inject(Dialogs);
  private readonly scenes = inject(Scenes);
  protected readonly session = inject(Session);
  protected readonly dateTime = dateTime;
  protected readonly timetableText = timetableText;
  protected readonly sceneIcon = sceneIcon;
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  private readonly scene = computed(() => this.scenes.find(this.proposal().command.scene));
  protected readonly icon = computed(() => { const scene = this.scene(); return scene ? lookOf(scene.icon).icon : sceneIcon; });
  protected readonly heading = computed(() => (this.proposal().command.when ? t('Ambiance à programmer') : t('Ambiance à lancer')));
  protected readonly groupLabel = computed(() => t('{{heading}} : {{title}}', { heading: this.heading(), title: this.proposal().target ?? this.proposal().command.title }));
  protected readonly changes = computed(() => {
    const names = this.proposal().command.changes ?? [];
    return names.length ? t('Ce qui changerait : {{names}}', { names: list(names) }) : t('Rien à changer en ce moment');
  });
  protected readonly missed = computed(() => {
    const names = this.proposal().command.missed ?? [];
    return names.length ? t('Pas de réponse en ce moment : {{names}}', { names: list(names) }) : null;
  });

  protected accept(): Promise<void> {
    return this.run(async () => {
      const scene = this.scene();
      const launched = (await this.assistant.accept(this.proposal().id)).command?.run;
      if (!launched) return;
      this.scenes.reload();
      if (!scene) return;
      const { SceneRunDialog } = await import('../pages/scenes/scene-run');
      void this.dialogs.open(SceneRunDialog, { scene, launched });
    });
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
      await this.assistant.refresh(this.proposal().id).catch(() => undefined);   // déjà servie, date passée : la fiche le dit
    } finally {
      this.busy.set(false);
    }
  }
}

const list = (names: string[]): string => new Intl.ListFormat(locale()).format(names);
