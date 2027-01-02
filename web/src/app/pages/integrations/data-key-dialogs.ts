import { HttpClient } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { Park } from '../../core/park';
import { Session } from '../../core/session';
import { AccountName } from '../../shared/account-name';
import { CopyField } from '../../shared/copy-field';
import { DateField } from '../../shared/date-field';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';
import { DataGuide } from './data-guide';

/** Créer un accès en lecture. Créé, il rend sa clé, montrée ensuite une seule fois. */
@Component({
  imports: [AccountName, DateField, DialogFrame, FormsModule, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="'Créer un accès en lecture' | translate" [label]="'Créer' | translate" [busy]="busy()" [error]="error()" (save)="save()" (cancel)="close()">
      <label class="form-label" for="data-name">{{ 'Nom' | translate }}</label>
      <input id="data-name" class="form-control mb-3" maxlength="80" [(ngModel)]="name" [placeholder]="'Excel de la comptabilité' | translate" />
      <fieldset class="mb-3">
        <legend class="form-label fs-6">{{ 'Lieux à lire' | translate }}</legend>
        <div class="form-text mt-0 mb-1">
          {{ session.isSuper() ? ('Aucun coché : tout le compte, lieux à venir compris.' | translate) : ('Cochez au moins un lieu.' | translate) }}
        </div>
        @for (place of park.places(); track place.id) {
          <div class="form-check">
            <input class="form-check-input" type="checkbox" [id]="'data-place-' + place.id" [checked]="places().has(place.id)" (change)="flip(place.id)" />
            <label class="form-check-label" [for]="'data-place-' + place.id">{{ place.name }}</label>
          </div>
        }
      </fieldset>
      <label class="form-label" for="data-last-day">{{ 'Dernier jour (facultatif)' | translate }}</label>
      <kiwibi-date fieldId="data-last-day" [minDate]="today" [(value)]="lastDay" />
      <div class="form-text mb-3">{{ 'Vide : il marche tant que vous ne le retirez pas.' | translate }}</div>
      <kiwibi-account-name [email]="session.profile()?.email" />
      <label class="form-label" for="data-password">{{ 'Votre mot de passe Kiwibi' | translate }}</label>
      <input id="data-password" type="password" class="form-control" autocomplete="current-password" [(ngModel)]="password" />
    </kiwibi-dialog>
  `,
})
export class DataKeyDialog extends DialogBase {
  /** Rempli à la création : la clé à montrer. */
  created: string | null = null;

  private readonly http = inject(HttpClient);
  protected readonly park = inject(Park);
  protected readonly session = inject(Session);
  protected readonly today = new Date();
  protected name = '';
  protected password = '';
  protected readonly lastDay = signal('');
  protected readonly places = signal(new Set<string>());

  protected flip(id: string): void {
    this.places.update((old) => {
      const next = new Set(old);
      if (!next.delete(id)) next.add(id);
      return next;
    });
  }

  protected save(): Promise<void> {
    return this.run(async () => {
      const answer = await firstValueFrom(this.http.post<{ key: string }>('/api/data-keys', {
        name: this.name, placeIds: [...this.places()], lastDay: this.lastDay() || null, password: this.password,
        timeZone: Intl.DateTimeFormat().resolvedOptions().timeZone,
      }));
      this.created = answer.key;
    });
  }
}

/** La marche à suivre, et la clé si elle vient d'être créée : elle ne se relit jamais. */
@Component({
  imports: [CopyField, DataGuide, DialogFrame, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="'Lire vos mesures depuis un autre outil' | translate" [label]="'Terminé' | translate" [closeOnly]="true" (save)="close()" (cancel)="close()">
      @if (key) {
        <kiwibi-copy fieldId="data-key" [label]="'Votre clé' | translate" [value]="key" />
        <p class="small text-secondary mt-2">{{ 'Gardez-la comme un mot de passe : elle ne sera plus montrée. Perdue, retirez cet accès et créez-en un autre.' | translate }}</p>
      }
      <kiwibi-data-guide />
    </kiwibi-dialog>
  `,
})
export class DataGuideDialog extends DialogBase {
  key = '';
}
