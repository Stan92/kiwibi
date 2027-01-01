import { TranslatePipe } from '@ngx-translate/core';
import { Component, ElementRef, input, signal, viewChild } from '@angular/core';
import { mark } from '../core/translation';

/** Une valeur à recopier ailleurs, avec un bouton pour la copier. */
@Component({
  selector: 'kiwibi-copy',
  imports: [TranslatePipe],
  template: `
    <label class="form-label" [for]="fieldId()">{{ label() }}</label>
    @if (lines()) {
      <textarea #field class="form-control kb-code mb-2" [class.kb-grow]="wrap()" readonly [attr.wrap]="wrap() ? 'soft' : 'off'" spellcheck="false" [rows]="lines()" [id]="fieldId()" [value]="value()"></textarea>
    }
    <div [class.input-group]="!lines()">
      @if (!lines()) {
        <input #field class="form-control kb-code" readonly [id]="fieldId()" [value]="value()" (focus)="$any($event.target).select()" />
      }
      <button type="button" class="btn btn-plain" (click)="copy()">
        <i class="bi" [class]="copied() ? 'bi-check-lg' : 'bi-copy'" aria-hidden="true"></i>
        {{ copied() ? (text.copied | translate) : (text.copy | translate) }}
      </button>
    </div>
    @if (manual()) {
      <div class="form-text" role="status">{{ 'Le texte est sélectionné : copiez-le avec Ctrl + C.' | translate }}</div>
    }
  `,
})
export class CopyField {
  readonly fieldId = input.required<string>();
  readonly label = input.required<string>();
  readonly value = input.required<string>();
  /** Un texte de plusieurs lignes, et combien en montrer. */
  readonly lines = input(0);
  /** Une longue commande va à la ligne ; un fichier garde les siennes. */
  readonly wrap = input(false);

  private readonly field = viewChild.required<ElementRef<HTMLInputElement | HTMLTextAreaElement>>('field');
  protected readonly copied = signal(false);
  protected readonly text = { copied: mark('Copié'), copy: mark('Copier') };
  protected readonly manual = signal(false);

  protected async copy(): Promise<void> {
    try {
      await navigator.clipboard.writeText(this.value());
      this.copied.set(true);
    } catch {
      // Le navigateur ne l'autorise qu'en HTTPS ou sur ce PC.
      this.field().nativeElement.select();
      this.manual.set(true);
    }
  }
}
