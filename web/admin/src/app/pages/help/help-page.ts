import { Component } from '@angular/core';
import { Band } from '@kiwibi/shared/band';
import { TranslatePipe } from '@ngx-translate/core';
import { HelpList } from './help-list';

/** « Demandes d'aide » : ce que les clients écrivent au support. */
@Component({
  imports: [Band, HelpList, TranslatePipe],
  template: `
    <kiwibi-band [heading]="'Demandes d\\'aide' | translate" [home]="'Administration' | translate" />
    <div class="kb-content">
      <p class="text-secondary">
        {{ 'Ce que les clients écrivent depuis « Aide et support », avec ce qui part de leur page. Celui qui répond prend la demande ; les autres ne reçoivent plus d\\'e-mail pour elle.' | translate }}
      </p>
      <kiwibi-help-list />
    </div>
  `,
})
export class HelpPage {}
