import { HttpClient, httpResource } from '@angular/common/http';
import { Component, computed, inject, input, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { Catalog } from '../../core/catalog';
import { Clock } from '../../core/clock';
import { errorMessage } from '../../core/errors';
import { latest } from '../../core/latest';
import { Modes } from '../../core/modes';
import { Question, askedText, closedText } from '../../core/questions';
import { refreshOnChange, reloader } from '../../core/refresh';
import { Rooms } from '../../core/rooms';
import { Automations, askIcon, chainText, emptyScenario, lineText, namesOf } from '../../core/scenarios';
import { Scenes } from '../../core/scenes';
import { Session } from '../../core/session';
import { t } from '../../core/translation';
import { Band } from '../../shared/band';

/** La page qu'ouvre la notification : la question, et deux grands boutons. */
@Component({
  imports: [Band, TranslatePipe],
  template: `
    <kiwibi-band [heading]="'Une question' | translate" />
    <div class="kb-content">
      @if (question(); as q) {
        <section class="kb-asking" aria-labelledby="question-text">
          <i class="bi" [class]="icon" aria-hidden="true"></i>
          <h2 id="question-text">{{ q.text }}</h2>
          <p class="text-secondary mb-0">{{ asked() }}</p>
          @if (closed(); as end) {
            <div class="kb-hint text-start" role="status">
              <i class="bi" [class]="end.icon" aria-hidden="true"></i>
              <span><strong>{{ end.title }}</strong><br />{{ end.detail }}</span>
            </div>
          } @else {
            <div class="kb-yes-no" role="group" aria-labelledby="question-text">
              <button type="button" class="btn btn-plain" [disabled]="busy()" (click)="answer(false)"><i class="bi bi-x-lg" aria-hidden="true"></i>{{ 'Non' | translate }}</button>
              <button type="button" class="btn btn-primary" [disabled]="busy()" (click)="answer(true)"><i class="bi bi-check-lg" aria-hidden="true"></i>{{ 'Oui' | translate }}</button>
            </div>
            @if (next(); as what) {
              <div class="card mb-0 text-start"><div class="card-body"><strong>{{ 'Si vous dites Oui' | translate }}</strong><div class="text-break">{{ what }}</div></div></div>
            }
          }
          @if (error(); as reason) { <p class="kb-alert mb-0" role="alert">{{ reason }}</p> }
          <p class="small text-secondary mb-0">{{ "Posée par l'automatisme « {{name}} »" | translate: { name: q.scenario } }}</p>
        </section>
      } @else if (resource.error()) {
        <p class="kb-alert" role="alert">{{ gone() ? ("Cette question n'existe plus, ou ne vous a pas été posée." | translate) : failure() }}</p>
      } @else {
        <p class="text-secondary" role="status">{{ 'Un instant…' | translate }}</p>
      }
    </div>
  `,
})
export class QuestionPage {
  /** Son identifiant, dans l'adresse. */
  readonly questionId = input.required<string>({ alias: 'question' });

  private readonly http = inject(HttpClient);
  private readonly clock = inject(Clock);
  private readonly catalog = inject(Catalog);
  private readonly rooms = inject(Rooms);
  private readonly scenes = inject(Scenes);
  private readonly modes = inject(Modes);
  private readonly session = inject(Session);
  protected readonly resource = httpResource<Question>(() => `/api/questions/${this.questionId()}`);
  protected readonly question = latest(this.resource, this.questionId);
  private readonly automations = httpResource<Automations>(() => '/api/automations');
  private readonly all = latest(this.automations);
  private readonly names = computed(() => namesOf(this.all(), (id) => this.catalog.of(id), this.session.profile()?.id ?? null,
    (target) => this.rooms.nameOf(target), this.scenes.nameOf, this.modes.nameOf));

  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly gone = computed(() => (this.resource.error() as { status?: number } | undefined)?.status === 404);
  protected readonly failure = computed(() => errorMessage(this.resource.error()));
  protected readonly asked = computed(() => askedText(this.question()!, this.question()!.state === 'open' ? this.clock.now() : Infinity));
  /** Le délai passé, l'écran le dit sans attendre le serveur. */
  protected readonly closed = computed(() => {
    const question = this.question()!;
    const late = question.state === 'open' && Date.parse(question.expiresAt) <= this.clock.now();
    return question.state === 'open' && !late ? null : closedText(late ? { ...question, state: 'expired' } : question, this.names());
  });
  protected readonly icon = askIcon;
  /** Ce qui partira. Rien tant que les noms des appareils ne sont pas arrivés. */
  protected readonly next = computed(() => {
    const [question, all] = [this.question()!, this.all()];
    if (!all || !this.catalog.ready() || !question.next.length) return null;
    const draft = all.scenarios.find((one) => one.id === question.scenarioId) ?? emptyScenario();
    const text = chainText(question.next, (step) => lineText(step, draft, this.names()) ?? t('une étape que vous ne voyez pas'));
    return text.charAt(0).toUpperCase() + text.slice(1);
  });

  private readonly reload = reloader(this.resource);

  constructor() {
    refreshOnChange(this.reload, 500);
  }

  protected async answer(yes: boolean): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      this.resource.set(await firstValueFrom(this.http.post<Question>(`/api/questions/${this.questionId()}/answer`, { yes })));
      // La suite a pu finir, et l'annoncer, avant cette réponse : « set » a alors arrêté la lecture qui l'apportait.
      this.reload();
    } catch (error) {
      this.error.set(errorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }
}
