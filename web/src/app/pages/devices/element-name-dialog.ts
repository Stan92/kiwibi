import { Component } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TranslatePipe } from '@ngx-translate/core';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';

/** Le nom d'un élément, gardé par la carte elle-même. Vide : il n'en a plus. */
@Component({
  imports: [DialogFrame, FormsModule, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="heading" [label]="'Renommer' | translate" [busy]="busy()" [error]="error()" (save)="run(rename)" (cancel)="close()">
      <label class="form-label" for="element-name">{{ 'Nom' | translate }}</label>
      <input id="element-name" class="form-control" [(ngModel)]="name" [attr.maxlength]="max" aria-describedby="element-name-help" />
      <div class="form-text" id="element-name-help">
        {{ 'La carte garde {{max}} octets au plus : un nom avec des accents peut revenir un peu plus court. Vide : plus de nom.' | translate: { max } }}
      </div>
    </kiwibi-dialog>
  `,
})
export class ElementNameDialog extends DialogBase {
  heading = '';
  name = '';
  max = 40;
  action: (name: string) => Promise<unknown> = async () => {};

  protected readonly rename = () => this.action(this.name.trim());
}
