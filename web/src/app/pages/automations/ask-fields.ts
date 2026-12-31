import { Component, ElementRef, computed, input, model, viewChild } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { delayText } from '../../core/alerts';
import { language } from '../../core/locale';
import { ScenarioPerson, ScenarioQuestion, askMinutes, maxMessage, messageMarks } from '../../core/scenarios';

/** « Demander d'abord » : la question, à qui, et le temps laissé pour répondre. */
@Component({
  selector: 'kiwibi-ask-fields',
  imports: [TranslatePipe],
  template: `
    <div>
      <label class="form-label" for="ask-text">{{ 'La question' | translate }}</label>
      <textarea #field id="ask-text" class="form-control" rows="2" [maxLength]="max" [placeholder]="'Il fait chaud : je mets le ventilateur ?' | translate" [value]="question().text" (input)="write(field.value)"></textarea>
      <div class="d-flex flex-wrap gap-2 mt-2" role="group" [attr.aria-label]="'Ajouter à la question' | translate">
        <button type="button" class="btn btn-sm btn-plain" (click)="insert(marks().device)">{{ "+ l'appareil" | translate }}</button>
        @if (measured()) {
          <button type="button" class="btn btn-sm btn-plain" (click)="insert(marks().value)">{{ '+ la valeur' | translate }}</button>
        }
      </div>
      @if (marked()) { <div class="form-text">{{ 'Sera lue ainsi : {{text}}' | translate: { text: preview() } }}</div> }
    </div>
    <div>
      <div class="form-label" id="ask-who">{{ 'À qui ?' | translate }}</div>
      <div class="btn-group w-100" role="group" aria-labelledby="ask-who">
        @if (me(); as id) {
          <button type="button" class="btn btn-plain" [class.active]="audience() === 'me'" [attr.aria-pressed]="audience() === 'me'" (click)="to([id])">{{ 'À moi' | translate }}</button>
        }
        @if (audience() === 'other') {
          <button type="button" class="btn btn-plain active" aria-pressed="true">{{ others() }}</button>
        }
        <button type="button" class="btn btn-plain" [class.active]="audience() === 'all'" [attr.aria-pressed]="audience() === 'all'" (click)="to(null)">{{ 'À toute la maison' | translate }}</button>
      </div>
      @if (audience() === 'all') { <div class="form-text">{{ 'La première réponse compte pour tout le monde.' | translate }}</div> }
    </div>
    <div>
      <div class="form-label" id="ask-delay">{{ 'Attendre une réponse' | translate }}</div>
      <div class="kb-segments" role="group" aria-labelledby="ask-delay">
        @for (one of delays; track one) {
          <button type="button" class="btn btn-plain" [class.active]="one === question().minutes" [attr.aria-pressed]="one === question().minutes" (click)="patch({ minutes: one })">{{ delayText(one) }}</button>
        }
      </div>
    </div>
    <p class="kb-hint mb-0">
      <i class="bi bi-shield-check" aria-hidden="true"></i>
      <span><strong>{{ "Sans réponse, rien n'est fait." | translate }}</strong> {{ "Pendant les heures calmes d'une personne, la question ne lui est pas posée." | translate }}</span>
    </p>
    <p class="form-text m-0">{{ 'Au moment du Oui, « Seulement si » est vérifié une seconde fois.' | translate }}</p>
  `,
  host: { class: 'kb-fields' },
})
export class AskFields {
  readonly question = model.required<ScenarioQuestion>();
  /** Celles qui ont accès au lieu du déclencheur. */
  readonly people = input.required<ScenarioPerson[]>();
  /** La personne connectée. Null si elle n'est pas de ce compte (une session d'assistance). */
  readonly me = input<string | null>(null);
  readonly measured = input(false);
  readonly preview = input('');

  protected readonly max = maxMessage;
  protected readonly delays = askMinutes;
  protected readonly delayText = delayText;
  protected readonly marks = computed(() => messageMarks[language()]);
  protected readonly marked = computed(() => this.question().text.includes('{') && this.preview() !== this.question().text.trim());
  private readonly field = viewChild.required<ElementRef<HTMLTextAreaElement>>('field');

  /** « other » : un autre administrateur se l'est adressée. */
  protected readonly audience = computed(() => {
    const { people } = this.question();
    return !people ? 'all' : people.length === 1 && people[0] === this.me() ? 'me' : 'other';
  });
  protected readonly others = computed(() => this.people().filter((p) => this.question().people?.includes(p.id)).map((p) => p.displayName).join(', ') || '…');

  protected to(people: string[] | null): void {
    this.patch({ people });
  }

  protected write(text: string): void {
    this.patch({ text });
  }

  protected patch(changes: Partial<ScenarioQuestion>): void {
    this.question.update((q) => ({ ...q, ...changes }));
  }

  /** À la place du curseur. */
  protected insert(mark: string): void {
    const field = this.field().nativeElement;
    field.setRangeText(mark, field.selectionStart, field.selectionEnd, 'end');
    if (field.value.length <= this.max) this.write(field.value);
    else field.value = this.question().text;
    field.focus();
  }
}
