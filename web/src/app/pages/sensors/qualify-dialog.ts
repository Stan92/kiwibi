import { HttpClient, httpResource } from '@angular/common/http';
import { Component, DestroyRef, OnInit, computed, effect, inject, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { errorMessage } from '../../core/errors';
import { dateTime } from '../../core/format';
import { latest } from '../../core/latest';
import { SensorMessage, SensorPreview, SensorValues, ValueRule, readingText } from '../../core/sensors';
import { t } from '../../core/translation';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';
import { SenseList, SenseRow, senseRows } from './sense-list';

/** Ce que veulent dire les valeurs d'un capteur du commerce : une liste à relire, déjà remplie quand Kiwibi a deviné. */
@Component({
  imports: [DialogFrame, SenseList, TranslatePipe],
  template: `
    <kiwibi-dialog
      [heading]="heading()" [label]="main()"
      [closeOnly]="!ready()" [busy]="busy()" [error]="error() ?? failure()" (save)="ready() ? save() : close()" (cancel)="close()"
    >
      @if (values(); as v) {
        @if (v.binary) {
          <p class="mb-0">{{ 'Ce capteur envoie des données brutes, sans nom ni texte. Kiwibi ne sait pas encore les lire ; ses messages sont gardés 7 jours.' | translate }}</p>
        } @else if (!rows().length) {
          <p class="mb-0">{{ "Ses messages ne contiennent aucune valeur à lire. S'il en envoie une autre sorte, revenez ici après." | translate }}</p>
        } @else {
          <p>
            @if (v.like) { {{ 'Le même modèle que « {{name}} » : voici ses réglages. Vérifiez, puis enregistrez.' | translate: { name: v.like } }} }
            @else if (v.qualified) { {{ 'Ses messages encore gardés seront relus avec vos changements.' | translate }} }
            @else { {{ "Dites ce que veut dire chaque valeur. Kiwibi a rempli ce qu'il a reconnu." | translate }} }
          </p>
          <kiwibi-senses [(rows)]="rows" [measures]="v.measures" [states]="v.states" />

          <section class="kb-well mt-3" aria-live="polite" [attr.aria-label]="'Ce que cela donnerait' | translate">
            <h3 class="h5 mb-2">{{ 'Sur ses derniers messages, cela donnerait' | translate }}</h3>
            @if (preview()?.problem; as problem) { <p class="mb-0 text-danger">{{ problem }}</p> }
            @else if (lines().length) {
              <ul class="list-unstyled mb-0 d-grid gap-1">
                @for (line of lines(); track $index) { <li><span class="text-secondary small me-2">{{ line.when }}</span><strong>{{ line.text }}</strong></li> }
              </ul>
            } @else if (preview()) { <p class="mb-0 text-secondary">{{ 'Rien à lire dans ses derniers messages.' | translate }}</p> }
            @else { <p class="mb-0 text-secondary">{{ 'Chargement…' | translate }}</p> }
          </section>

          <div class="mt-3">
            <label class="form-label" for="sensor-model">{{ 'Nom de ce modèle (facultatif)' | translate }}</label>
            <input id="sensor-model" class="form-control" maxlength="60" [value]="model()" (input)="model.set($any($event.target).value)" />
            <p class="form-text mb-0">{{ 'Au prochain capteur identique, ces réglages seront proposés tout de suite.' | translate }}</p>
          </div>
          @if (v.qualified && v.twins) {
            <fieldset class="mt-3">
              <legend class="h5">{{ 'Pour qui ?' | translate }}</legend>
              <div class="form-check">
                <input id="sensor-alone" class="form-check-input" type="radio" name="sensor-who" [checked]="!twins()" (change)="twins.set(false)" />
                <label class="form-check-label" for="sensor-alone">{{ 'Ce capteur seulement' | translate }}</label>
              </div>
              <div class="form-check">
                <input id="sensor-twins" class="form-check-input" type="radio" name="sensor-who" [checked]="twins()" (change)="twins.set(true)" />
                <label class="form-check-label" for="sensor-twins">{{ v.model ? ('Tous les « {{model}} »' | translate: { model: v.model }) : ('Tous ceux du même modèle' | translate) }}</label>
                <p class="form-text mb-0">{{ others() }}</p>
              </div>
            </fieldset>
          }
          <details class="mt-3" (toggle)="raw.set($any($event.target).open)">
            <summary>{{ 'Ses derniers messages, tels quels' | translate }}</summary>
            @for (message of messages(); track message.id) {
              <div class="small mt-2"><strong class="kb-code text-break">{{ message.topic || ('Sans adresse' | translate) }}</strong></div>
              <pre class="kb-code small bg-body-tertiary p-2 mb-0 overflow-auto" tabindex="0">{{ message.text }}</pre>
            }
          </details>
        }
      } @else if (!failure()) {
        <p class="text-secondary mb-0">{{ 'Chargement…' | translate }}</p>
      }
    </kiwibi-dialog>

  `,
})
export class QualifyDialog extends DialogBase implements OnInit {
  sensor = { id: '', name: '' };

  private readonly http = inject(HttpClient);
  protected readonly values = signal<SensorValues | null>(null);
  protected readonly rows = signal<SenseRow[]>([]);
  protected readonly model = signal('');
  protected readonly failure = signal<string | null>(null);
  protected readonly ready = computed(() => this.rows().length > 0 && !this.values()!.binary);
  /** Aussi tous ceux du modèle qui ont encore les mêmes réglages. */
  protected readonly twins = signal(false);
  protected readonly others = computed(() => this.values()!.twins === 1
    ? t("Un autre a ces réglages. Ceux que vous avez réglés à part ne changent pas.")
    : t("Les {{count}} autres qui ont ces réglages. Ceux que vous avez réglés à part ne changent pas.", { count: this.values()!.twins }));
  protected readonly main = computed(() => {
    if (!this.ready()) return t('Fermer');
    if (!this.values()!.qualified) return t("C'est bon");
    return this.twins() ? t('Corriger les {{count}} capteurs', { count: this.values()!.twins + 1 }) : t('Enregistrer');
  });
  protected readonly heading = computed(() =>
    this.values()?.qualified ? t('Les valeurs de {{name}}', { name: this.sensor.name }) : t('Qualifier {{name}}', { name: this.sensor.name }));

  /** Ce qui part au serveur. Une saisie ne demande un aperçu qu'après un court arrêt. */
  private readonly body = computed(() => ({ model: this.model(), values: this.rows().map((r) => r.rule) }));
  private readonly settled = signal<{ values: ValueRule[] } | null>(null);
  private readonly previewing = httpResource<SensorPreview>(() =>
    this.settled() ? { url: `/api/sensors/${this.sensor.id}/preview`, method: 'POST', body: this.settled() } : undefined);
  protected readonly preview = latest(this.previewing);
  protected readonly lines = computed(() => (this.preview()?.lines ?? []).map((line) => ({
    when: dateTime(line.at),
    text: readingText(line.items),
  })));

  protected readonly raw = signal(false);
  private readonly rawList = httpResource<{ items: SensorMessage[] }>(() => (this.raw() ? `/api/sensors/${this.sensor.id}/messages` : undefined));
  protected readonly messages = computed(() => (this.rawList.hasValue() ? this.rawList.value().items.slice(0, 5) : []));

  constructor() {
    super();
    let wait: ReturnType<typeof setTimeout> | undefined;
    effect(() => {
      const body = this.body();
      clearTimeout(wait);
      if (body.values.length) wait = setTimeout(() => this.settled.set(body), 300);
    });
    inject(DestroyRef).onDestroy(() => clearTimeout(wait));
  }

  async ngOnInit(): Promise<void> {
    try {
      const values = await firstValueFrom(this.http.get<SensorValues>(`/api/sensors/${this.sensor.id}/values`));
      this.values.set(values);
      this.model.set(values.model ?? '');
      this.rows.set(senseRows(values.values));
    } catch (error) {
      this.failure.set(errorMessage(error));
    }
  }

  protected save(): Promise<void> {
    return this.run(() => firstValueFrom(this.http.put(`/api/sensors/${this.sensor.id}/rule`, { ...this.body(), twins: this.twins() })));
  }
}
