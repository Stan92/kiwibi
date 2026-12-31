import { HttpClient } from '@angular/common/http';
import { Component, OnInit, computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { DialogBase } from '@kiwibi/shared/dialog-base';
import { DialogFrame } from '@kiwibi/shared/dialog-frame';
import { firstValueFrom } from 'rxjs';
import { mark, t } from '@kiwibi/core/translation';
import { TranslatePipe } from '@ngx-translate/core';
import { CatalogSignal, SignalRow, describeUses } from '../../core/models';

/** Ajouter ou modifier une mesure ou un événement. Le code ne change jamais : les cartes l'envoient. */
@Component({
  imports: [ReactiveFormsModule, DialogFrame, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="heading()" [label]="(row ? texts.save : texts.add) | translate" [busy]="busy()" [error]="error()" (save)="save()" (cancel)="close()">
      <div [formGroup]="form">
        <label class="form-label" for="signal-code">{{ 'Code' | translate }}</label>
        <input id="signal-code" class="form-control kb-code" formControlName="code" autocomplete="off" spellcheck="false" />
        <p class="form-text">
          @if (row) {{{ 'Le code ne change pas : les cartes l’envoient.' | translate }}}
          @else {{{ 'Minuscules sans accent, chiffres et « _ ». Il ne pourra plus changer.' | translate }}}
        </p>
        <label class="form-label" for="signal-name">{{ 'Nom' | translate }}</label>
        <input id="signal-name" class="form-control mb-3" formControlName="name" maxlength="60" autocomplete="off" />
        <label class="form-label" for="signal-name-en">{{ 'Nom en anglais' | translate }}</label>
        <input id="signal-name-en" class="form-control" formControlName="english" maxlength="60" lang="en" autocomplete="off" />
        <p class="form-text">{{ 'Vide : le nom français est montré.' | translate }}</p>
        @if (kind === 'measure') {
          <div class="row g-3">
            <div class="col-6">
              <label class="form-label" for="signal-unit">{{ 'Unité' | translate }}</label>
              <input id="signal-unit" class="form-control" formControlName="unit" maxlength="12" autocomplete="off" />
            </div>
            <div class="col-6">
              <label class="form-label" for="signal-decimals">{{ 'Décimales' | translate }}</label>
              <input id="signal-decimals" type="number" min="0" max="6" class="form-control" formControlName="decimals" />
            </div>
            <div class="col-6">
              <label class="form-label" for="signal-min">{{ 'Minimum' | translate }}</label>
              <input id="signal-min" type="number" class="form-control" formControlName="min" />
            </div>
            <div class="col-6">
              <label class="form-label" for="signal-max">{{ 'Maximum' | translate }}</label>
              <input id="signal-max" type="number" class="form-control" formControlName="max" />
            </div>
          </div>
          <p class="form-text">{{ 'Une valeur hors limites est ignorée à son arrivée. Vide : pas de limite.' | translate }}</p>
          @if (unitChanged()) {
            <div class="kb-alert mt-2" role="status">
              <i class="bi bi-exclamation-triangle" aria-hidden="true"></i>
              {{ 'Elle sert déjà ({{uses}}). Les mesures déjà reçues ne sont pas converties : elles gardent leur ancienne unité.' | translate: { uses: used } }}
            </div>
          }
        } @else {
          <div class="form-check">
            <input id="signal-alert" type="checkbox" class="form-check-input" formControlName="alert" />
            <label class="form-check-label" for="signal-alert">{{ 'À signaler comme un problème' | translate }}</label>
          </div>
          <p class="form-text">{{ 'Il compte alors dans les problèmes du tableau de bord de Kiwibi.' | translate }}</p>
        }
      </div>
    </kiwibi-dialog>
  `,
})
export class SignalDialog extends DialogBase implements OnInit {
  kind: 'measure' | 'event' = 'measure';
  /** Null : un ajout. */
  row: SignalRow | null = null;

  private readonly http = inject(HttpClient);
  protected readonly texts = { save: mark('Enregistrer'), add: mark('Ajouter') };
  protected readonly form = inject(NonNullableFormBuilder).group({
    code: '', name: '', english: '', unit: '', decimals: 0, min: null as number | null, max: null as number | null, alert: false,
  });
  private readonly unit = toSignal(this.form.controls.unit.valueChanges);
  /** Ce qui s'en sert, à l'affichage : suit la langue. */
  protected get used(): string {
    return this.row?.uses.length ? describeUses(this.row.uses) : '';
  }
  protected readonly unitChanged = computed(() =>
    !!this.row && this.row.uses.length > 0 && (this.unit() ?? '').trim() !== (this.row.signal.unit ?? ''));
  protected readonly heading = computed(() => this.kind === 'measure'
    ? (this.row ? t('Modifier une mesure') : t('Ajouter une mesure'))
    : (this.row ? t('Modifier un événement') : t('Ajouter un événement')));

  ngOnInit(): void {
    if (!this.row) return;
    const s = this.row.signal;
    this.form.setValue({ code: s.code, name: s.name, english: this.row.english ?? '', unit: s.unit ?? '', decimals: s.decimals, min: s.min, max: s.max, alert: s.alert });
    this.form.controls.code.disable();
  }

  protected save(): Promise<void> {
    return this.run(async () => {
      const value = this.form.getRawValue();
      const body: Partial<CatalogSignal> = this.kind === 'measure'
        ? { code: value.code.trim(), name: value.name, unit: value.unit, decimals: value.decimals ?? 0, min: value.min, max: value.max }
        : { code: value.code.trim(), name: value.name, alert: value.alert };
      const url = `/api/catalog/${this.kind === 'measure' ? 'measures' : 'events'}`;
      const sent = { signal: body, english: value.english };
      await firstValueFrom(this.row ? this.http.put(`${url}/${this.row.signal.code}`, sent) : this.http.post(url, sent));
    });
  }
}
