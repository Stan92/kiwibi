import { HttpClient } from '@angular/common/http';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { AnnouncementKind, announcementKinds } from '@kiwibi/core/announcements';
import { PageError } from '@kiwibi/core/errors';
import { AnnouncementBanner } from '@kiwibi/shared/announcement-banner';
import { DateTimeField } from '@kiwibi/shared/date-time-field';
import { DialogBase } from '@kiwibi/shared/dialog-base';
import { DialogFrame } from '@kiwibi/shared/dialog-frame';
import { firstValueFrom } from 'rxjs';
import { dateTime } from '@kiwibi/core/format';
import { TranslatePipe } from '@ngx-translate/core';
import { mark, t } from '@kiwibi/core/translation';
import { AnnouncementRow } from '../../core/models';

/** Dans une heure, à la minute ronde. */
function inAnHour(): Date {
  const date = new Date(Date.now() + 3_600_000);
  date.setSeconds(0, 0);
  return date;
}

/** Publier une annonce, ou changer le texte et la fin d'une annonce à venir ou en cours. */
@Component({
  imports: [ReactiveFormsModule, AnnouncementBanner, DateTimeField, DialogFrame, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="(row ? texts.edit : texts.add) | translate" [label]="(row ? texts.save : texts.publish) | translate"
      [busy]="busy()" [error]="error()" (save)="save()" (cancel)="close()">
      <div [formGroup]="form">
        <label class="form-label" for="announcement-kind">{{ 'Sorte' | translate }}</label>
        <select id="announcement-kind" class="form-select" formControlName="kind">
          @for (k of kinds; track k.code) {
            <option [value]="k.code">{{ k.name | translate }}</option>
          }
        </select>
        <p class="form-text">{{ kindHint() }}</p>

        <label class="form-label" for="announcement-text">{{ 'Texte' | translate }}</label>
        <textarea id="announcement-text" class="form-control" rows="3" maxlength="300" formControlName="text"></textarea>
        <p class="form-text">{{ '{{count}} / 300 caractères, sans mise en forme.' | translate: { count: (text() ?? '').length } }}</p>

        <div class="mb-3">
            <label class="form-label" for="announcement-start">{{ 'Début' | translate }}</label>
            @if (row) {
              <p class="form-control-plaintext py-0" id="announcement-start">{{ dateTime(row.announcement.startsAt) }}</p>
              <p class="form-text mb-0">{{ 'Le début ne change plus.' | translate }}</p>
            } @else {
              <kiwibi-date-time fieldId="announcement-start" [timeLabel]="'début' | translate" [minDate]="today" [(value)]="startsAt" />
              <p class="form-text mb-0">{{ 'Vide : tout de suite.' | translate }}</p>
            }
        </div>
        <label class="form-label" for="announcement-end">{{ 'Fin' | translate }}</label>
        <kiwibi-date-time fieldId="announcement-end" [timeLabel]="'fin' | translate" [minDate]="today" [(value)]="endsAt" />
        <p class="form-text">{{ 'Une semaine au plus après le début.' | translate }}</p>

        <h3 class="h6 mt-4">{{ 'Aperçu' | translate }}</h3>
        <kiwibi-announcement-banner [announcement]="preview()" [framed]="true" />
      </div>
    </kiwibi-dialog>
  `,
})
export class AnnouncementDialog extends DialogBase implements OnInit {
  /** Null : une nouvelle annonce. */
  row: AnnouncementRow | null = null;

  private readonly http = inject(HttpClient);
  protected readonly texts = { add: mark('Nouvelle annonce'), edit: mark('Modifier l’annonce'), save: mark('Enregistrer'), publish: mark('Publier') };
  protected readonly kinds = (Object.keys(announcementKinds) as AnnouncementKind[]).map((code) => ({ code, ...announcementKinds[code] }));
  protected readonly form = inject(NonNullableFormBuilder).group({ kind: 'information' as AnnouncementKind, text: '' });
  protected readonly startsAt = signal<Date | null>(null);
  protected readonly endsAt = signal<Date | null>(inAnHour());
  protected readonly today = new Date(new Date().setHours(0, 0, 0, 0));
  protected readonly dateTime = dateTime;
  protected readonly text = toSignal(this.form.controls.text.valueChanges, { initialValue: '' });
  private readonly kind = toSignal(this.form.controls.kind.valueChanges, { initialValue: 'information' as AnnouncementKind });
  protected readonly kindHint = computed(() => this.kind() === 'incident'
    ? t('Bandeau rouge, que les clients ne peuvent pas masquer.')
    : this.kind() === 'maintenance' ? t('Bandeau orange, que chacun peut masquer.') : t('Bandeau bleu, que chacun peut masquer.'));
  protected readonly preview = computed(() => ({
    kind: this.kind(), text: (this.text() ?? '').trim() || t('Le texte de l’annonce.'), canHide: this.kind() !== 'incident',
  }));

  ngOnInit(): void {
    if (!this.row) return;
    const a = this.row.announcement;
    this.form.setValue({ kind: a.kind, text: a.text });
    this.endsAt.set(new Date(a.endsAt));
    this.form.controls.kind.disable();
  }

  protected save(): Promise<void> {
    return this.run(async () => {
      const value = this.form.getRawValue();
      const end = this.endsAt();
      if (!end) throw new PageError(t('Choisissez la fin de l’annonce.'));
      const body = { kind: value.kind, text: value.text, startsAt: this.startsAt()?.toISOString() ?? null, endsAt: end.toISOString() };
      await firstValueFrom(this.row
        ? this.http.put(`/api/announcements/${this.row.announcement.id}`, body)
        : this.http.post('/api/announcements', body));
    });
  }
}
