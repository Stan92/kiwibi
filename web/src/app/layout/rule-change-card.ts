import { TranslatePipe } from '@ngx-translate/core';
import { Component, computed, inject, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { RuleDraft, ruleText } from '../core/alerts';
import { Assistant, RuleChangeProposal } from '../core/assistant';
import { Catalog } from '../core/catalog';
import { errorMessage } from '../core/errors';
import { Session } from '../core/session';
import { mark, t } from '../core/translation';

const gestures = {
  edit: { title: mark('Modification proposée'), button: mark('Modifier la règle'), done: mark('Règle modifiée.') },
  suspend: { title: mark('Suspension proposée'), button: mark('Suspendre'), done: mark('Règle suspendue.') },
  resume: { title: mark('Reprise proposée'), button: mark('Reprendre'), done: mark('La règle prévient de nouveau.') },
  delete: { title: mark('Suppression proposée'), button: mark('Supprimer'), done: mark('Règle supprimée.') },
};

/** Un changement de règle préparé par l'assistant : rien ne bouge si la personne n'appuie pas ici. */
@Component({
  selector: 'kiwibi-rule-change',
  imports: [TranslatePipe, RouterLink],
  host: { class: 'kb-proposal', role: 'group', '[attr.aria-label]': 'label()' },
  template: `
    @let card = proposal();
    @let change = card.change;
    <p class="small text-secondary mb-1"><i class="bi bi-bell me-1" aria-hidden="true"></i>{{ words().title }}</p>
    <p class="mb-1"><strong class="text-break">{{ change.before.name }}</strong>{{ card.target ? ', ' + card.target : '' }}</p>
    @if (renamed()) {
      <p class="mb-1 text-break">{{ 'Nouveau nom : {{name}}' | translate: { name: change.after.name } }}</p>
    }
    @if (before() === after()) {
      <p class="mb-1">{{ before() }}</p>
    } @else {
      <p class="mb-1"><span class="text-secondary">{{ 'Avant :' | translate }}</span> {{ before() }}<br /><span class="text-secondary">{{ 'Après :' | translate }}</span>&ngsp;<strong>{{ after() }}</strong></p>
    }
    @if (card.state === 'accepted') {
      <p class="mb-0"><i class="bi bi-check-lg me-1" aria-hidden="true"></i>{{ words().done }} <a routerLink="/alerts">{{ 'Voir les alertes' | translate }}</a></p>
    } @else if (card.state === 'dismissed') {
      <p class="text-secondary mb-0">{{ 'Proposition écartée.' | translate }}</p>
    } @else if (change.outdated) {
      <p class="text-secondary mb-0">{{ 'Cette règle a été modifiée ou supprimée depuis. Refaites votre demande.' | translate }}</p>
    } @else {
      @if (consequence(); as text) {
        <p class="mb-1">{{ text }}</p>
      }
      @if (change.before.roomId) {
        <p class="mb-1">{{ 'Cette règle vaut pour tous les appareils de la pièce.' | translate }}</p>
      } @else if (change.before.placeId) {
        <p class="mb-1">{{ 'Cette règle vaut pour tous les appareils du lieu.' | translate }}</p>
      }
      @if (error(); as message) {
        <p class="kb-alert mb-2" role="alert">{{ message }}</p>
      }
      @if (session.canManage()) {
        <div class="d-flex flex-wrap gap-2 mt-2">
          <button
            type="button" class="btn btn-sm" [class]="change.gesture === 'delete' ? 'btn-danger' : 'btn-primary'" [disabled]="busy()" (click)="accept()"
          >{{ words().button }}</button>
          <button type="button" class="btn btn-sm btn-plain" [disabled]="busy()" (click)="dismiss()">{{ 'Ignorer' | translate }}</button>
        </div>
      }
    }
  `,
})
export class RuleChangeCard {
  readonly proposal = input.required<RuleChangeProposal>();

  private readonly assistant = inject(Assistant);
  private readonly catalog = inject(Catalog);
  protected readonly session = inject(Session);

  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly words = computed(() => {
    const { title, button, done } = gestures[this.proposal().change.gesture];
    return { title: t(title), button: t(button), done: t(done) };
  });
  protected readonly label = computed(() => t('{{heading}} : {{title}}', { heading: this.words().title, title: this.proposal().change.before.name }));

  private readonly vocabulary = computed(() => {
    const device = this.proposal().change.before.deviceId;
    return device ? this.catalog.of(device) : this.catalog.all();
  });
  protected readonly before = computed(() => this.said(this.proposal().change.before));
  protected readonly after = computed(() => this.said(this.proposal().change.after));
  protected readonly renamed = computed(() => this.proposal().change.before.name !== this.proposal().change.after.name);

  /** Ce que la personne pourrait ne pas attendre. */
  protected readonly consequence = computed(() => {
    const { gesture, enabled, open, alerts } = this.proposal().change;
    if (gesture === 'delete')
      return !alerts ? t('C\'est définitif.')
        : alerts > 1 ? t('Ses {{count}} alertes, en cours et passées, seront effacées aussi. C\'est définitif.', { count: alerts })
        : t('Son alerte sera effacée aussi. C\'est définitif.');
    const closing = open ? (open > 1 ? t('Ses {{count}} alertes en cours seront fermées.', { count: open }) : t('Son alerte en cours sera fermée.')) : '';
    if (gesture === 'suspend') return `${t('Elle ne préviendra plus, mais restera dans la liste.')} ${closing}`.trim();
    return gesture === 'edit' && !enabled ? t('Elle est suspendue, et le restera.') : closing;
  });

  private said(rule: RuleDraft): string {
    const text = ruleText(rule, this.vocabulary());
    return rule.urgent ? t('{{text}} (urgente)', { text }) : text;
  }

  protected accept(): Promise<void> {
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
    }
    this.busy.set(false);
  }
}
