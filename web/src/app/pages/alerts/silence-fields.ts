import { httpResource } from '@angular/common/http';
import { Component, computed, input, linkedSignal, model } from '@angular/core';
import { toObservable } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { TranslatePipe } from '@ngx-translate/core';
import { filter, firstValueFrom } from 'rxjs';
import { delayText } from '../../core/alerts';
import { dateTime } from '../../core/format';
import { latest } from '../../core/latest';
import { PastSilences, Sign, Silence, SilenceDraft, clockText, earliest, pastSilencesText, silenceSpans } from '../../core/silence';
import { t } from '../../core/translation';
import { TimeField } from '../../shared/time-field';

/** Ce qu'on demande pour « Aucun signe » : combien de temps, à quelles heures, par quels détecteurs, et avec l'accord de la personne. */
@Component({
  selector: 'kiwibi-silence-fields',
  imports: [FormsModule, TimeField, TranslatePipe],
  template: `
    @if (signs()?.length === 0) {
      <div class="kb-alert mb-3" role="status">
        <i class="bi bi-info-circle" aria-hidden="true"></i>{{ 'Il faut ici un détecteur de mouvement, une caméra qui reconnaît les personnes, ou un détecteur de porte.' | translate }}
      </div>
    } @else {
      <div class="form-label" id="silence-span-title">{{ 'Pendant combien de temps ?' | translate }}</div>
      <div class="kb-chips mb-3" role="group" aria-labelledby="silence-span-title">
        @for (span of spans; track span) {
          <button type="button" class="btn btn-plain" [class.active]="!other() && minutes() === span * 60" [attr.aria-pressed]="!other() && minutes() === span * 60" (click)="choose(span)">
            {{ delayText(span * 60) }}
          </button>
        }
        <button type="button" class="btn btn-plain" [class.active]="other()" [attr.aria-pressed]="other()" (click)="other.set(true)">{{ 'Autre' | translate }}</button>
        @if (other()) {
          <input
            type="number" class="form-control kb-short" min="1" max="24" step="0.5" name="silence-hours" [attr.aria-label]="'Durée en heures' | translate"
            [ngModel]="minutes() / 60" (ngModelChange)="minutes.set(round($event))" />
          <span aria-hidden="true">{{ 'heures' | translate }}</span>
        }
      </div>

      <div class="form-label" aria-hidden="true">{{ 'À quelles heures ?' | translate }}</div>
      <div class="d-flex flex-wrap align-items-center gap-2 mb-1">
        <kiwibi-time name="silence-from" [label]="'Début de la surveillance' | translate" [ngModel]="value().from" (ngModelChange)="change({ from: $event })" />
        <span aria-hidden="true">{{ 'à' | translate }}</span>
        <kiwibi-time name="silence-to" [label]="'Fin de la surveillance' | translate" [ngModel]="value().to" (ngModelChange)="change({ to: $event })" />
      </div>
      <div class="form-text mb-3" role="status">
        @if (value().from && value().from === value().to) { {{ 'Jour et nuit : une nuit calme peut suffire à vous prévenir.' | translate }} }
        @else if (soonest(); as time) { {{ 'Le matin, le compte repart de zéro : jamais de message avant {{time}}.' | translate: { time: clockText(time) } }} }
        @else { {{ 'La durée doit être plus courte que ces heures.' | translate }} }
      </div>

      @if (signs(); as list) {
        <div class="mb-3" role="group" aria-labelledby="silence-signs-title">
          <div class="form-label" id="silence-signs-title">{{ 'Ce qui compte comme un signe' | translate }}</div>
          @for (sign of list; track sign.key) {
            <label class="form-check form-switch">
              <input #kept type="checkbox" role="switch" class="form-check-input" [checked]="chosen().has(sign.key)" (change)="pick(sign.key, kept.checked)" />
              <span class="form-check-label text-break">
                {{ sign.name }}
                <small class="d-block text-secondary">{{ detail(sign) }}</small>
              </span>
            </label>
          }
          <div class="form-text">{{ 'Un seul suffit à rassurer. Un chat ou un chien compte aussi.' | translate }}</div>
        </div>
      } @else {
        <p class="text-secondary">{{ 'Chargement…' | translate }}</p>
      }
      @if (past(); as text) {
        <div class="kb-sun mb-3" role="status"><i class="bi bi-graph-up" aria-hidden="true"></i><span>{{ text }}</span></div>
      }
      @if (agreed(); as known) {
        <p class="mb-2"><i class="bi bi-check-lg me-1" aria-hidden="true"></i>{{ 'Accord de la personne noté par {{name}} le {{date}}.' | translate: { name: known.consentBy, date: dateTime(known.consentAt) } }}</p>
      } @else {
        <label class="form-check form-switch">
          <input #agrees type="checkbox" role="switch" class="form-check-input" [checked]="value().consent" (change)="change({ consent: agrees.checked })" />
          <span class="form-check-label">
            {{ "La personne qui vit ici est au courant et d'accord" | translate }}
            <small class="d-block text-secondary">{{ 'Nécessaire pour enregistrer.' | translate }}</small>
          </span>
        </label>
      }
      <p class="kb-hint mt-2 mb-0">
        <i class="bi bi-info-circle" aria-hidden="true"></i>
        <span>{{ "Ce n'est pas un système de secours : une panne ou une coupure peut l'empêcher de vous prévenir." | translate }}</span>
      </p>
    }
  `,
})
export class SilenceFields {
  /** Un appareil, ou à défaut un lieu et peut-être une de ses pièces. */
  readonly device = input<string | null>(null);
  readonly place = input<string | null>(null);
  readonly room = input<string | null>(null);
  /** L'accord déjà noté, tant que la règle regarde le même endroit. */
  readonly agreed = input<Silence | null>(null);
  readonly minutes = model.required<number>();
  readonly value = model.required<SilenceDraft>();

  protected readonly spans = silenceSpans;
  protected readonly delayText = delayText;
  protected readonly dateTime = dateTime;
  protected readonly clockText = clockText;
  protected readonly round = (hours: number | null) => Math.round((hours ?? 0) * 60);

  private readonly where = computed((): Record<string, string> | null => {
    const [device, place, room] = [this.device(), this.place(), this.room()];
    return device ? { device } : place ? { place, ...(room && { room }) } : null;
  });
  private readonly found = httpResource<Sign[]>(() => (this.where() ? { url: '/api/alert-rules/signs', params: this.where()! } : undefined));
  protected readonly signs = latest(this.found, computed(() => JSON.stringify(this.where())));
  private readonly listed = toObservable(computed(() => !this.where() || !!this.signs() || this.found.status() === 'error'));
  /** La liste de cet endroit est lue : avant, enregistrer partirait sans aucun signe. */
  settled(): Promise<boolean> {
    return firstValueFrom(this.listed.pipe(filter((listed) => listed)));
  }

  protected readonly other = linkedSignal<boolean, boolean>({
    source: () => !silenceSpans.some((hours) => hours * 60 === this.minutes()), computation: (odd, before) => before?.value || odd,
  });
  protected readonly soonest = computed(() => earliest(this.value(), this.minutes()));

  /** Ce qui compte : le choix de la règle, sinon tout sauf ce qu'on porte. Seulement ce qui existe ici. */
  protected readonly chosen = computed(() => {
    const [list, kept] = [this.signs() ?? [], this.value().signs];
    const here = list.filter((sign) => kept.includes(sign.key));
    return new Set((here.length || this.touched() ? here : list.filter((sign) => sign.usual)).map((sign) => sign.key));
  });
  private readonly touched = linkedSignal({ source: this.where, computation: () => false });
  /** Ce qui sera envoyé : la règle, avec les signes tels qu'ils sont montrés. */
  readonly draft = computed((): SilenceDraft => ({ ...this.value(), signs: [...this.chosen()] }));

  private readonly tried = httpResource<PastSilences | null>(() => {
    const { from, to, timeZone, signs } = this.draft();
    return signs.length && from && to && this.minutes() >= 60 && this.minutes() <= 1440
      ? { url: '/api/alert-rules/silences', method: 'POST', body: { from, to, timeZone, signs, minutes: this.minutes() } } : undefined;
  });
  /** Le texte reste pendant qu'un autre réglage s'essaie : la fenêtre ne saute pas. */
  protected readonly past = linkedSignal<PastSilences | null | undefined, string | null>({
    source: () => (this.tried.status() === 'resolved' ? this.tried.value() : undefined),
    computation: (found, before) => (found ? pastSilencesText(found)
      : found === null ? t('Moins de trois jours de signes : Kiwibi ne peut pas encore dire ce qui est habituel.') : before?.value ?? null),
  });

  protected choose(hours: number): void {
    this.other.set(false);
    this.minutes.set(hours * 60);
  }

  protected change(part: Partial<SilenceDraft>): void {
    this.value.update((value) => ({ ...value, ...part }));
  }

  protected pick(key: string, kept: boolean): void {
    const signs = new Set(this.chosen());
    if (kept) signs.add(key);
    else signs.delete(key);
    this.touched.set(true);
    this.change({ signs: [...signs] });
  }

  /** « Mouvement · ne répond plus ». */
  protected detail({ signal, holder, online }: Sign): string {
    const what = signal === 'motion' ? t('Mouvement') : signal === 'person' ? t('Personne vue') : /contact$/.test(signal) ? t("S'ouvre ou se ferme") : t('Présence');
    return [what, holder, online ? null : t('Ne répond plus')].filter(Boolean).join(' · ');
  }
}
