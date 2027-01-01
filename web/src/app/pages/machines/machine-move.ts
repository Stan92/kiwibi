import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { MachineBoxes, lineText } from '../../core/machines';
import { t } from '../../core/translation';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';

/** La machine a été branchée à un autre boîtier, ou le sien l'a oubliée. */
@Component({
  imports: [DialogFrame, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="'Changer de boîtier' | translate" [label]="'Changer' | translate" [busy]="busy() || !chosen()" [error]="error()" (save)="save()" (cancel)="close()">
      <p>{{ 'Branchez « {{name}} » au boîtier choisi. Ses courbes et ses automatismes restent.' | translate: { name: machine.name } }}</p>
      <div class="d-grid gap-2" role="radiogroup" [attr.aria-label]="'Le boîtier' | translate">
        @for (one of ways(); track one.key) {
          <div class="form-check">
            <input class="form-check-input" type="radio" name="box" [id]="'box-' + $index" [disabled]="!one.online" [checked]="chosen() === one" (change)="chosen.set(one)" />
            <label class="form-check-label" [for]="'box-' + $index">{{ one.name }} <span class="d-block small text-secondary">{{ one.detail }}</span></label>
          </div>
        } @empty { <p class="mb-0 text-secondary">{{ 'Aucun boîtier.' | translate }}</p> }
      </div>
    </kiwibi-dialog>
  `,
})
export class MachineMoveDialog extends DialogBase {
  machine = { id: '', name: '' };

  private readonly http = inject(HttpClient);
  private readonly boxes = inject(MachineBoxes);
  protected readonly ways = computed(() => (this.boxes.all() ?? []).flatMap((box) => box.lines.map((line) => ({
    key: `${box.id} ${line.id}`, boxId: box.id, line: line.id, name: box.name, online: box.online,
    detail: `${box.online ? t('En ligne') : t('Hors ligne')} · ${lineText(line, box.lines.length > 1)}`,
  }))));
  protected readonly chosen = signal<{ boxId: string; line: string } | null>(null);

  protected save(): Promise<void> {
    const { boxId, line } = this.chosen()!;
    return this.run(() => firstValueFrom(this.http.post(`/api/machines/${encodeURIComponent(this.machine.id)}/move`, { boxId, line })));
  }
}
