import { TranslatePipe } from '@ngx-translate/core';
import { Component, computed, inject, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { RuleDraft, delayText, ruleText } from '../core/alerts';
import { Assistant, RuleProposal } from '../core/assistant';
import { Catalog } from '../core/catalog';
import { errorMessage } from '../core/errors';
import { Session } from '../core/session';
import { Dialogs } from '../shared/dialogs';
import { t } from '../core/translation';

/** Une règle préparée par l'assistant : elle n'existe que si la personne appuie ici. */
@Component({
  selector: 'kiwibi-proposal',
  imports: [TranslatePipe, RouterLink],
  host: { class: 'kb-proposal', role: 'group', '[attr.aria-label]': 'groupLabel()' },
  template: `
    @let card = proposal();
    <p class="small text-secondary mb-1"><i class="bi bi-bell me-1" aria-hidden="true"></i>{{ "Règle d'alerte proposée" | translate }}</p>
    <p class="mb-1"><strong class="text-break">{{ card.rule.name }}</strong></p>
    <p class="mb-1">{{ text() }}</p>
    @if (card.rule.urgent) {
      <p class="mb-1"><i class="bi bi-exclamation-triangle me-1" aria-hidden="true"></i>{{ 'Urgente : prévient aussi pendant les heures calmes.' | translate }}</p>
    }
    @if (card.state === 'accepted') {
      <p class="mb-0"><i class="bi bi-check-lg me-1" aria-hidden="true"></i>{{ 'Règle créée.' | translate }}&ngsp;<a routerLink="/alerts">{{ 'Voir les alertes' | translate }}</a></p>
    } @else if (card.state === 'dismissed') {
      <p class="text-secondary mb-0">{{ 'Proposition écartée.' | translate }}</p>
    } @else if (card.target === null) {
      <p class="text-secondary mb-0">{{ "Ce lieu ou cet appareil n'existe plus." | translate }}</p>
    } @else {
      @if (card.rule.roomId) {
        <p class="mb-1">
          {{ 'Pour la pièce « {{room}} »{{names}}. Les appareils rangés plus tard dans cette pièce seront surveillés aussi.' | translate: { room: card.target, names: namesText() } }}
        </p>
      } @else if (card.rule.placeId) {
        <p class="mb-1">
          {{ 'Pour tout le lieu « {{place}} »{{names}}. Les appareils ajoutés plus tard dans ce lieu seront surveillés aussi.' | translate: { place: card.target, names: namesText() } }}
        </p>
      } @else {
        <p class="mb-1">{{ "Pour l'appareil « {{device}} »." | translate: { device: card.target } }}</p>
      }
      @if (already(); as already) {
        <p class="mb-1"><strong>{{ 'Déjà le cas maintenant' | translate }}</strong>{{ " : {{value}}. L'alerte partira {{delay}}." | translate: { value: already, delay: delay() } }}</p>
      }
      @if (card.same) {
        <p class="mb-1">{{ 'Une règle active surveille déjà la même chose : « {{rule}} ».' | translate: { rule: card.same } }}</p>
      }
      @if (error(); as message) {
        <p class="kb-alert mb-2" role="alert">{{ message }}</p>
      }
      @if (session.canManage()) {
        <div class="d-flex flex-wrap gap-2 mt-2">
          <button type="button" class="btn btn-sm btn-primary" [disabled]="busy()" (click)="accept()">{{ 'Créer la règle' | translate }}</button>
          <button type="button" class="btn btn-sm btn-plain" [disabled]="busy()" (click)="edit()">{{ 'Modifier' | translate }}</button>
          <button type="button" class="btn btn-sm btn-plain" [disabled]="busy()" (click)="dismiss()">{{ 'Ignorer' | translate }}</button>
        </div>
      }
    }
  `,
})
export class ProposalCard {
  readonly proposal = input.required<RuleProposal>();

  private readonly assistant = inject(Assistant);
  private readonly catalog = inject(Catalog);
  private readonly dialogs = inject(Dialogs);
  protected readonly session = inject(Session);

  protected readonly groupLabel = computed(() => t('Règle proposée : {{name}}', { name: this.proposal().rule.name }));
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  private readonly words = computed(() => {
    const device = this.proposal().rule.deviceId;
    return device ? this.catalog.of(device) : this.catalog.all();
  });
  protected readonly text = computed(() => ruleText(this.proposal().rule, this.words()));
  protected readonly names = computed(() => this.proposal().devices.map((d) => d.name).join(', '));
  protected readonly namesText = computed(() => (this.names() ? t(' : {{names}}', { names: this.names() }) : ''));
  /** « Sonde (3 °C) » : ceux pour qui la condition est déjà vraie. */
  protected readonly already = computed(() => {
    const { rule, devices } = this.proposal();
    return devices.filter((d) => d.now)
      .map((d) => (d.value === null ? d.name : `${d.name} (${this.words().measure({ metric: rule.signal ?? '', value: d.value })})`))
      .join(', ');
  });
  protected readonly delay = computed(() => {
    const { kind, minutes } = this.proposal().rule;
    // Hors ligne, le délai court depuis la dernière nouvelle : il est peut-être déjà passé.
    if (!minutes || kind === 'change' || kind === 'battery') return t('tout de suite');
    return kind === 'offline' ? t('dès que le silence aura duré {{delay}}', { delay: delayText(minutes) }) : t('si cela dure plus de {{delay}}', { delay: delayText(minutes) });
  });

  protected accept(): Promise<void> {
    return this.run(() => this.assistant.accept(this.proposal().id));
  }

  protected dismiss(): Promise<void> {
    return this.run(() => this.assistant.dismiss(this.proposal().id));
  }

  protected async edit(): Promise<void> {
    const { id, rule, target, devices } = this.proposal();
    // Chargée à part : la plupart des visites n'ouvrent pas cette fenêtre.
    const { RuleDialog } = await import('../pages/alerts/rule-dialog');
    await this.dialogs.open(RuleDialog, {
      draft: rule, device: rule.deviceId ? { id: rule.deviceId, name: target! } : null, devices: rule.placeId ? devices : [],
      submit: (changed: RuleDraft) => this.assistant.accept(id, changed),
    });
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
