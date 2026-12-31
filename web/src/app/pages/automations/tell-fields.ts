import { Component, ElementRef, computed, input, linkedSignal, model, viewChild } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { language } from '../../core/locale';
import { ScenarioMessage, ScenarioPerson, maxMessage, messageMarks } from '../../core/scenarios';

type Audience = 'me' | 'all' | 'some';

/** Un message d'un scénario : à qui, et ce qu'il dit. */
@Component({
  selector: 'kiwibi-tell-fields',
  imports: [TranslatePipe],
  template: `
    <div>
      <div class="form-label" id="tell-who">{{ 'Qui ?' | translate }}</div>
      <div class="btn-group w-100" role="group" aria-labelledby="tell-who">
        @if (me()) {
          <button type="button" class="btn btn-plain" [class.active]="audience() === 'me'" [attr.aria-pressed]="audience() === 'me'" (click)="choose('me')">{{ 'Moi' | translate }}</button>
        }
        <button type="button" class="btn btn-plain" [class.active]="audience() === 'all'" [attr.aria-pressed]="audience() === 'all'" (click)="choose('all')">{{ 'Tout le lieu' | translate }}</button>
        <button type="button" class="btn btn-plain" [class.active]="audience() === 'some'" [attr.aria-pressed]="audience() === 'some'" (click)="choose('some')">{{ 'Choisir' | translate }}</button>
      </div>
      @switch (audience()) {
        @case ('all') {
          <div class="form-text">{{ 'Toutes les personnes qui ont accès à ce lieu, y compris celles qui arriveront plus tard.' | translate }}</div>
        }
        @case ('some') {
          <div class="kb-people" role="group" aria-labelledby="tell-who">
            @for (person of people(); track person.id) {
              <label class="form-check">
                <input type="checkbox" class="form-check-input" [checked]="message().people?.includes(person.id)" (change)="toggle(person.id)" />
                <span class="form-check-label text-break">{{ person.displayName }}</span>
              </label>
            }
          </div>
        }
      }
      @if (gone()) {
        <div class="form-text kb-warning">{{ "Une des personnes choisies n'a plus accès à ce lieu : choisissez de nouveau." | translate }}</div>
      }
    </div>
    <div>
      <label class="form-label" for="tell-text">{{ 'Message' | translate }}</label>
      <textarea #field id="tell-text" class="form-control" rows="3" [maxLength]="max" [value]="message().text" (input)="write(field.value)"></textarea>
    </div>
    <div>
      <div class="form-text mt-0 mb-1" id="tell-add">{{ 'Ajouter au message :' | translate }}</div>
      <div class="d-flex flex-wrap gap-2" role="group" aria-labelledby="tell-add">
        <button type="button" class="btn btn-sm btn-plain" (click)="insert(marks().device)">{{ "+ l'appareil" | translate }}</button>
        <button type="button" class="btn btn-sm btn-plain" (click)="insert(marks().time)">{{ "+ l'heure" | translate }}</button>
        @if (measured()) {
          <button type="button" class="btn btn-sm btn-plain" (click)="insert(marks().value)">{{ '+ la valeur' | translate }}</button>
        }
      </div>
    </div>
    @if (preview()) {
      <div>
        <div class="form-text mt-0 mb-1">{{ 'Ce qui sera reçu :' | translate }}</div>
        <div class="kb-received"><strong>{{ heading() }}</strong><br />{{ preview() }}</div>
      </div>
    }
    <p class="form-text m-0">{{ "Chacun garde ses réglages : e-mail, téléphone, heures calmes." | translate }}</p>
  `,
  host: { class: 'kb-fields' },
})
export class TellFields {
  readonly message = model.required<ScenarioMessage>();
  /** Celles qui ont accès au lieu du déclencheur. */
  readonly people = input.required<ScenarioPerson[]>();
  /** La personne connectée. Null si elle n'est pas de ce compte (une session d'assistance). */
  readonly me = input<string | null>(null);
  readonly measured = input(false);
  readonly heading = input('');
  readonly preview = input('');

  protected readonly max = maxMessage;
  protected readonly marks = computed(() => messageMarks[language()]);
  private readonly field = viewChild.required<ElementRef<HTMLTextAreaElement>>('field');

  /** « Choisir » reste choisi, même quand il ne reste que soi. */
  protected readonly audience = linkedSignal<string[] | null, Audience>({
    source: () => this.message().people,
    computation: (people, before) => (!people ? 'all' : before?.value === 'some' || people.length !== 1 || people[0] !== this.me() ? 'some' : 'me'),
  });
  protected readonly gone = computed(() => this.message().people?.some((id) => !this.people().some((p) => p.id === id)) ?? false);

  protected choose(audience: Audience): void {
    const known = this.kept();
    this.audience.set(audience);
    this.message.update((m) => ({ ...m, people: audience === 'all' ? null : audience === 'me' ? [this.me()!] : known }));
  }

  protected toggle(id: string): void {
    const people = this.kept();
    this.message.update((m) => ({ ...m, people: people.includes(id) ? people.filter((p) => p !== id) : [...people, id] }));
  }

  /** Les personnes choisies, sans celles qui n'ont plus accès au lieu. */
  private kept(): string[] {
    return (this.message().people ?? []).filter((id) => this.people().some((p) => p.id === id));
  }

  protected write(text: string): void {
    this.message.update((m) => ({ ...m, text }));
  }

  /** À la place du curseur. */
  protected insert(mark: string): void {
    const field = this.field().nativeElement;
    field.setRangeText(mark, field.selectionStart, field.selectionEnd, 'end');
    if (field.value.length <= this.max) this.write(field.value);
    else field.value = this.message().text;
    field.focus();
  }
}
