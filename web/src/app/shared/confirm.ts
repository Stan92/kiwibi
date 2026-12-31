import { Component } from '@angular/core';
import { DialogBase } from './dialog-base';
import { DialogFrame } from './dialog-frame';

@Component({
  imports: [DialogFrame],
  template: `
    <kiwibi-dialog
      [heading]="title" [label]="label" [danger]="true" [busy]="busy()" [error]="error()"
      (save)="run(action)" (cancel)="close()"
    >
      <p class="mb-0">{{ text }}</p>
    </kiwibi-dialog>
  `,
})
export class Confirm extends DialogBase {
  title = '';
  text = '';
  label = '';
  action: () => Promise<unknown> = async () => {};
}
