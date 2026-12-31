import { Component, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { PageError } from '@kiwibi/core/errors';
import { t } from '@kiwibi/core/translation';
import { DateField } from '@kiwibi/shared/date-field';
import { DialogBase } from '@kiwibi/shared/dialog-base';
import { DialogFrame } from '@kiwibi/shared/dialog-frame';
import { TranslatePipe } from '@ngx-translate/core';
import { NoteKind, noteKinds, noteMaxText } from '../../core/models';

/** Ce qu'une note envoie au serveur, à l'ajout comme à la modification. */
export interface NoteDraft {
  kind: NoteKind;
  text: string;
  remindOn: string | null;
  pinned: boolean;
}

/** Écrire une note interne, ou modifier la sienne. */
@Component({
  imports: [DateField, DialogFrame, FormsModule, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="heading" [label]="label" [busy]="busy()" [error]="error()" (save)="save()" (cancel)="close()">
      <div class="row g-3 mb-3">
        <div class="col-md-6">
          <label class="form-label" for="note-kind">{{ 'Sorte' | translate }}</label>
          <select class="form-select" id="note-kind" name="kind" [ngModel]="kind()" (ngModelChange)="kind.set($event)">
            @for (k of kinds; track k.code) { <option [value]="k.code">{{ k.name | translate }}</option> }
          </select>
        </div>
        @if (kind() === 'todo') {
          <div class="col-md-6">
            <label class="form-label" for="note-remind">{{ 'Rappel le (facultatif)' | translate }}</label>
            <kiwibi-date fieldId="note-remind" [value]="remindOn()" (valueChange)="remindOn.set($event)" />
          </div>
        }
      </div>
      <label class="form-label" for="note-text">{{ 'Note' | translate }}</label>
      <textarea
        class="form-control" rows="5" id="note-text" name="text" [maxlength]="max"
        [ngModel]="text()" (ngModelChange)="text.set($event)" aria-describedby="note-hint"
      ></textarea>
      <div class="form-text mb-3" id="note-hint">
        {{ 'Écrivez des faits, pas de jugement : un client peut demander à les lire.' | translate }}
        <span class="ms-1">{{ text().length }} / {{ max }}</span>
      </div>
      @if (adding) {
        <div class="form-check">
          <input class="form-check-input" type="checkbox" id="note-pinned" name="pinned" [ngModel]="pinned()" (ngModelChange)="pinned.set($event)" />
          <label class="form-check-label" for="note-pinned">{{ 'Épingler en tête de la fiche' | translate }}</label>
        </div>
      }
    </kiwibi-dialog>
  `,
})
export class NoteDialog extends DialogBase {
  heading = '';
  label = '';
  /** À l'ajout seulement : une note existante s'épingle depuis la liste. */
  adding = true;
  start: Partial<NoteDraft> = {};
  action: (draft: NoteDraft) => Promise<unknown> = async () => {};

  protected readonly kinds = noteKinds;
  protected readonly max = noteMaxText;
  protected readonly kind = signal<NoteKind>('remark');
  protected readonly text = signal('');
  protected readonly remindOn = signal('');
  protected readonly pinned = signal(false);

  ngOnInit(): void {
    this.kind.set(this.start.kind ?? 'remark');
    this.text.set(this.start.text ?? '');
    this.remindOn.set(this.start.remindOn ?? '');
  }

  protected save(): Promise<void> {
    return this.run(async () => {
      const text = this.text().trim();
      if (!text) throw new PageError(t('Écrivez la note.'));
      const kind = this.kind();
      await this.action({ kind, text, remindOn: kind === 'todo' && this.remindOn() ? this.remindOn() : null, pinned: this.pinned() });
    });
  }
}
