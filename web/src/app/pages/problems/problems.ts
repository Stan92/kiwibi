import { Component } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { Band } from '../../shared/band';
import { FaultLog } from './fault-log';

/** « Journal des pannes ». */
@Component({
  imports: [Band, FaultLog, TranslatePipe],
  template: `
    <kiwibi-band [heading]="'Journal des pannes' | translate" />
    <div class="kb-content">
      <kiwibi-fault-log />
    </div>
  `,
})
export class Problems {}
