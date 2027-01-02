import { TranslatePipe } from '@ngx-translate/core';
import { httpResource } from '@angular/common/http';
import { Component, ElementRef, computed, effect, inject, input, output, signal, untracked, viewChild } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { Assistant, CommandProposal, MessageProposal, Proposal, RuleChangeProposal, RuleProposal, ScenarioProposal, Source, deviceIn, guidePage, linkOf, maxQuestion, readingName, weatherSite } from '../core/assistant';
import { Clock } from '../core/clock';
import { errorMessage } from '../core/errors';
import { ago } from '../core/format';
import { latest } from '../core/latest';
import { Page } from '../core/models';
import { readChoice, saveChoice } from '../core/storage';
import { Confirm } from '../shared/confirm';
import { Dialogs } from '../shared/dialogs';
import { Dictate } from '../shared/dictate';
import { Pager } from '../shared/pager';
import { CommandCard } from './command-card';
import { LightsCard } from './lights-card';
import { SceneCard } from './scene-card';
import { MessageCard } from './message-card';
import { OutputCard } from './output-card';
import { ProposalCard } from './proposal-card';
import { RuleChangeCard } from './rule-change-card';
import { ScenarioCard } from './scenario-card';
import { t } from '../core/translation';

interface Conversation {
  id: string;
  title: string;
  lastAt: string;
}

/** Le volet de l'assistant : poser une question sur ses appareils, et retrouver ses conversations. */
@Component({
  selector: 'kiwibi-assistant-panel',
  imports: [TranslatePipe, CommandCard, Dictate, LightsCard, MessageCard, OutputCard, Pager, ProposalCard, RouterLink, RuleChangeCard, ScenarioCard, SceneCard],
  host: { class: 'kb-drawer kb-assistant', '[class.open]': 'open()', '[attr.inert]': "open() ? null : ''" },
  template: `
    <section aria-labelledby="assistant-title">
      <header>
        <i class="bi bi-chat-dots" aria-hidden="true"></i>
        <h2 class="h3 mb-0" id="assistant-title">{{ listing() ? text().conversations : text().assistant }}</h2>
        <button
          type="button" class="btn btn-sm btn-plain ms-auto" [attr.aria-label]="'Nouvelle conversation' | translate" [title]="'Nouvelle conversation' | translate"
          [disabled]="assistant.busy()" (click)="restart()"
        ><i class="bi bi-plus-lg" aria-hidden="true"></i></button>
        <button
          type="button" class="btn btn-sm btn-plain" [class.active]="listing()" [attr.aria-pressed]="listing()"
          [attr.aria-label]="'Vos conversations' | translate" [title]="'Vos conversations' | translate" [disabled]="assistant.busy()" (click)="list()"
        ><i class="bi bi-list-ul" aria-hidden="true"></i></button>
        <button type="button" class="btn-close" [attr.aria-label]="'Fermer' | translate" (click)="dismiss.emit()"></button>
      </header>

      @if (listing()) {
        <div class="kb-talk">
          @if (problem() ?? (resource.error() ? text().unread : null); as message) {
            <p role="alert">{{ message }}</p>
          }
          @if (conversations(); as page) {
            <ul class="list-unstyled mb-0">
              @for (row of page.items; track row.id) {
                <li class="kb-conversation">
                  <button type="button" class="btn" (click)="show(row.id)">
                    <strong class="text-break">{{ row.title }}</strong>
                    <span class="small text-secondary">{{ since(row.lastAt) }}</span>
                  </button>
                  <button type="button" class="btn btn-sm btn-plain" [attr.aria-label]="text().remove(row.title)" (click)="remove(row)">
                    <i class="bi bi-trash" aria-hidden="true"></i>
                  </button>
                </li>
              } @empty {
                <li class="text-secondary">{{ "Aucune conversation pour l'instant." | translate }}</li>
              }
            </ul>
            @if (page.total > page.size) {
              <kiwibi-pager
                [label]="'conversations' | translate" [current]="page.number" [total]="page.total" [size]="page.size" (choose)="number.set($event)"
              />
            }
          }
        </div>
      } @else {
        <div class="kb-talk" role="log" [attr.aria-label]="'Conversation' | translate" [attr.aria-busy]="assistant.busy()" #talk>
          @if (!informed()) {
            <div class="kb-notice">
              <p><strong>{{ 'Avant de commencer' | translate }}</strong></p>
              @if (admin()) {
                <p>{{ "Pour répondre, l'administration envoie à un service d'IA (Claude ou OpenAI, selon sa clé) votre question et ce qu'elle lit du parc : comptes, rôles, dates, modèles et versions des appareils." | translate }}</p>
                <p>{{ "Elle n'envoie jamais les noms des lieux ni des appareils des clients, leurs positions, leurs mesures ni leurs adresses." | translate }}</p>
              } @else {
                <p>
                  @if (assistant.status.hasValue() && assistant.status.value().ownHost; as host) {
                    {{ "Pour répondre, Kiwibi envoie à l'IA choisie pour votre compte ({{host}}) votre question, les noms de vos lieux et de vos appareils, et les valeurs qu'il lit." | translate: { host } }}
                  } @else {
                  {{ "Pour répondre, Kiwibi envoie à un service d'IA (Claude ou OpenAI, selon la clé de votre compte) votre question, les noms de vos lieux et de vos appareils, et les valeurs qu'il lit." | translate }}
                  }
                </p>
                <p>{{ "Il n'envoie jamais vos photos, vos positions, vos adresses ni vos clés." | translate }}</p>
              }
              <button type="button" class="btn btn-primary" (click)="accept()">{{ "J'ai compris" | translate }}</button>
            </div>
          } @else if (!assistant.turns().length) {
            <p class="text-secondary">
              @if (admin()) {
                {{ "Posez une question sur le parc : comptes, appareils, versions, demandes, journal. L'assistant lit et répond ; il ne fait rien de lui-même." | translate }}
              } @else if (autoSend()) {
                {{ "Posez une question sur vos appareils et leurs mesures. L'assistant lit et répond." | translate }}
              } @else {
                {{ "Posez une question sur vos appareils et leurs mesures. L'assistant lit et répond ; il ne fait rien de lui-même." | translate }}
              }
              @if (proposes() && autoSend()) {
                {{ "Il peut aussi préparer une règle d'alerte (« préviens-moi si… »), que vous validez ou non, et envoyer une commande (« mets le volume à 40 ») sans attendre votre accord, comme vous l'avez choisi dans « Mon compte »." | translate }}
              } @else if (proposes()) {
                {{ "Il peut aussi préparer une règle d'alerte (« préviens-moi si… ») ou une commande (« mets le volume à 40 »), que vous validez ou non." | translate }}
              }
            </p>
            <ul class="list-unstyled d-grid gap-2">
              @for (example of examples(); track example) {
                <li><button type="button" class="btn btn-plain text-start w-100" (click)="ask(example)">{{ example }}</button></li>
              }
            </ul>
          }
          @for (turn of assistant.turns(); track $index) {
            <p class="kb-question"><span class="visually-hidden">{{ 'Vous :' | translate }} </span>{{ turn.question }}</p>
            <div class="kb-answer">
              @if (turn.text) {
                <p class="kb-answer-text">{{ turn.text }}</p>
              }
              @if (turn.error) {
                <p class="kb-alert" role="alert">{{ turn.error }}</p>
              } @else if (!turn.done && !turn.text) {
                <p class="text-secondary"><span class="spinner-border spinner-border-sm me-2" aria-hidden="true"></span>{{ readingName(turn.reading) }}</p>
              }
              @for (proposal of turn.proposals; track proposal.id) {
                @if (isCommand(proposal)) {
                  @if (proposal.command.room) { <kiwibi-lights [proposal]="proposal" /> } @else if (proposal.command.scene) { <kiwibi-scene-card [proposal]="proposal" /> } @else { <kiwibi-command [proposal]="proposal" /> }
                } @else if (isRule(proposal)) {
                  <kiwibi-proposal [proposal]="proposal" />
                } @else if (isChange(proposal)) {
                  <kiwibi-rule-change [proposal]="proposal" />
                } @else if (isScenario(proposal)) {
                  <kiwibi-scenario [proposal]="proposal" />
                } @else if (isMessage(proposal)) {
                  <kiwibi-message [proposal]="proposal" />
                }
              }
              @for (output of turn.outputs; track output.id) {
                <kiwibi-output [output]="output" />
              }
              @if (turn.sources.length) {
                <ul class="kb-sources" [attr.aria-label]="'Vérifier dans Kiwibi' | translate">
                  @for (source of turn.sources; track $index) {
                    @if (outside(source); as address) {
                      <li><a [href]="address" target="_blank" rel="noopener"><i class="bi" [class]="icons[source.kind]" aria-hidden="true"></i>{{ source.label }}</a></li>
                    } @else {
                      @let link = linkOf(source);
                      <li><a [routerLink]="link.path" [queryParams]="link.query"><i class="bi" [class]="icons[source.kind]" aria-hidden="true"></i>{{ source.label }}</a></li>
                    }
                  }
                </ul>
              }
            </div>
          }
        </div>
        @if (informed()) {
          <form class="kb-ask" (submit)="$event.preventDefault(); ask(field.value)">
            <label class="visually-hidden" for="assistant-question">{{ 'Votre question' | translate }}</label>
            <textarea
              #field id="assistant-question" class="form-control" rows="2" [attr.maxlength]="maxQuestion" [placeholder]="'Votre question' | translate"
              enterkeyhint="send" (keydown.enter)="enter($event)" [attr.aria-describedby]="admin() ? 'assistant-hint' : null"
            ></textarea>
            <kiwibi-dictate [field]="field" [assistant]="assistant" [disabled]="assistant.busy()" />
            <button type="submit" class="btn btn-primary" [attr.aria-label]="'Envoyer' | translate" [title]="'Envoyer' | translate" [disabled]="assistant.busy()">
              <i class="bi bi-send" aria-hidden="true"></i>
            </button>
            @if (admin()) {
              <p class="kb-ask-hint small text-secondary" id="assistant-hint">
                {{ "Ne tapez pas de nom ni d'adresse : désignez une personne par son compte et son rôle." | translate }}
              </p>
            }
          </form>
        }
      }
    </section>
  `,
})
export class AssistantPanel {
  readonly open = input.required<boolean>();
  /** Il peut préparer des fiches (règles, commandes) : selon le rôle de la personne. */
  readonly proposes = input(false);
  /** Dans l'administration : ses textes, ses exemples. */
  readonly admin = input(false);
  readonly dismiss = output<void>();

  protected readonly assistant = inject(Assistant);
  private readonly router = inject(Router);
  private readonly dialogs = inject(Dialogs);
  private readonly clock = inject(Clock);

  protected readonly maxQuestion = maxQuestion;
  protected readonly readingName = readingName;
  protected readonly isCommand = (proposal: Proposal): proposal is CommandProposal => !!proposal.command;
  protected readonly isChange = (proposal: Proposal): proposal is RuleChangeProposal => !!proposal.change;
  protected readonly isMessage = (proposal: Proposal): proposal is MessageProposal => !!proposal.message;
  /** L'adresse d'une source qui n'est pas dans Kiwibi : la météo, une page du guide. */
  protected readonly outside = (source: Source) => (source.kind === 'weather' ? weatherSite : source.kind === 'guide' && source.page ? guidePage(source.page) : null);
  protected readonly isScenario = (proposal: Proposal): proposal is ScenarioProposal => !!proposal.scenario;
  protected readonly isRule = (proposal: Proposal): proposal is RuleProposal => !!proposal.rule;
  protected readonly linkOf = linkOf;
  protected readonly icons = {
    device: 'bi-cpu', measure: 'bi-graph-up', events: 'bi-clock-history', alerts: 'bi-bell', places: 'bi-house',
    account: 'bi-person-gear', people: 'bi-people', signIns: 'bi-door-open', weather: 'bi-cloud-sun', automations: 'bi-diagram-2', photos: 'bi-camera', fleet: 'bi-heart-pulse', integrations: 'bi-plug', history: 'bi-clock-history', walls: 'bi-tablet-landscape', scenes: 'bi-stars', guide: 'bi-book', faults: 'bi-tools',
  };
  /** Ses commandes partent sans accord (choix de la personne, permis dans le compte) : l'accueil ne doit pas dire le contraire. */
  protected readonly autoSend = computed(() => {
    const status = this.assistant.status;
    return !this.admin() && status.hasValue() && status.value().autoSend && status.value().autoSendAllowed;
  });
  protected readonly examples = computed(() => this.admin()
    ? [t('Combien de comptes ont été créés ce mois-ci ?'), t('Quelles versions du SDK sont en service ?'), t('Que sais-tu faire ?')]
    : [t('Y a-t-il quelque chose d\'anormal ?'), t('Que s\'est-il passé aujourd\'hui ?'), t('Quels appareils sont hors ligne ?')]);
  protected readonly text = computed(() => ({
    conversations: t('Conversations'), assistant: t('Assistant'),
    unread: t('Vos conversations n’ont pas pu être lues.'),
    remove: (title: string) => t('Supprimer « {{title}} »', { title }),
  }));

  /** Dit une fois par navigateur : ce qui part chez le service d'IA. */
  protected readonly informed = signal(readChoice('assistant') === 'informed');
  protected readonly listing = signal(false);
  protected readonly number = signal(1);
  protected readonly problem = signal<string | null>(null);
  protected readonly resource = httpResource<Page<Conversation>>(() =>
    this.open() && this.listing() ? { url: '/api/ai/conversations', params: { page: this.number() } } : undefined,
  );
  protected readonly conversations = latest(this.resource);

  private readonly field = viewChild<ElementRef<HTMLTextAreaElement>>('field');
  private readonly dictate = viewChild(Dictate);
  private readonly talk = viewChild<ElementRef<HTMLElement>>('talk');

  constructor() {
    // La fin de la réponse reste en vue pendant qu'elle s'écrit.
    effect(() => {
      this.assistant.turns();
      const talk = this.talk()?.nativeElement;
      if (talk) setTimeout(() => (talk.scrollTop = talk.scrollHeight));
    });
    // Une demande écrite dans une page.
    effect(() => {
      const question = this.assistant.wanted();
      if (question === null || !this.open() || !this.informed()) return;
      untracked(() => {
        this.assistant.wanted.set(null);
        this.listing.set(false);
        void this.assistant.ask(question, deviceIn(this.router.url));
      });
    });
    // Le volet fermé n'écoute plus.
    effect(() => {
      if (!this.open()) untracked(() => this.dictate()?.cancel());
    });
    // Au clavier d'un téléphone, il ne s'ouvre pas de lui-même : il cacherait la moitié du volet.
    effect(() => {
      if (this.open() && matchMedia('(pointer: fine)').matches) untracked(() => setTimeout(() => this.field()?.nativeElement.focus()));
    });
  }

  protected since(date: string): string {
    return ago(date, this.clock.now());
  }

  protected accept(): void {
    this.informed.set(true);
    saveChoice('assistant', 'informed');
    setTimeout(() => this.field()?.nativeElement.focus());
  }

  protected enter(event: Event): void {
    // Majuscule + Entrée passe à la ligne ; Entrée valide aussi un mot en cours de composition, à ne pas envoyer.
    const key = event as KeyboardEvent;
    if (key.shiftKey || key.isComposing) return;
    event.preventDefault();
    this.ask(this.field()!.nativeElement.value);
  }

  protected ask(text: string): void {
    const question = text.trim();
    if (!question || this.assistant.busy()) return;
    this.dictate()?.cancel();
    this.field()!.nativeElement.value = '';
    void this.assistant.ask(question, deviceIn(this.router.url));
  }

  protected restart(): void {
    this.assistant.restart();
    this.listing.set(false);
  }

  protected list(): void {
    this.problem.set(null);
    this.number.set(1);
    this.listing.update((listing) => !listing);
  }

  protected async show(id: string): Promise<void> {
    try {
      await this.assistant.open(id);
      this.listing.set(false);
    } catch (error) {
      this.problem.set(errorMessage(error));
    }
  }

  protected async remove(row: Conversation): Promise<void> {
    const dialog = await this.dialogs.open(Confirm, {
      title: t('Supprimer la conversation'), label: t('Supprimer'), text: t('« {{title}} » sera effacée définitivement.', { title: row.title }),
      action: () => this.assistant.remove(row.id),
    });
    if (!dialog.done) return;
    // La dernière d'une page : la page d'avant prend sa place.
    if (this.conversations()?.items.length === 1 && this.number() > 1) this.number.update((n) => n - 1);
    else this.resource.reload();
  }
}
