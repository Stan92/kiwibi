import { HttpClient, httpResource } from '@angular/common/http';
import { Component, OnInit, computed, effect, inject, signal, untracked } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { Park } from '../../core/park';
import { refreshOnChange, reloader } from '../../core/refresh';
import { Sensor, SensorAccess } from '../../core/sensors';
import { t } from '../../core/translation';
import { CopyField } from '../../shared/copy-field';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';

/** Ajouter ou modifier un capteur du commerce. Après un ajout, « access » contient ce qu'il faut y recopier. */
@Component({
  imports: [ReactiveFormsModule, DialogFrame, TranslatePipe],
  template: `
    <kiwibi-dialog
      [heading]="sensor ? ('Modifier un capteur' | translate) : ('Ajouter un capteur du commerce' | translate)"
      [label]="sensor ? ('Enregistrer' | translate) : ('Ajouter' | translate)"
      [busy]="busy()" [error]="error()" (save)="save()" (cancel)="close()"
    >
      <div [formGroup]="form">
        <label class="form-label" for="sensor-name">{{ 'Son nom' | translate }}</label>
        <input id="sensor-name" class="form-control mb-3" formControlName="name" maxlength="60" />
        <label class="form-label" for="sensor-place">{{ 'Où est-il ?' | translate }}</label>
        <select id="sensor-place" class="form-select" formControlName="placeId">
          @for (place of park.places(); track place.id) {
            <option [value]="place.id">{{ place.name }}</option>
          }
        </select>
      </div>
      @if (!sensor) {
        <p class="kb-hint mt-3 mb-0">
          {{ "Il doit savoir envoyer ses données en MQTT, avec une liaison chiffrée (TLS). C'est écrit dans sa notice ou dans son application." | translate }}
        </p>
      }
    </kiwibi-dialog>
  `,
})
export class SensorDialog extends DialogBase implements OnInit {
  sensor: Sensor | null = null;
  /** Le lieu proposé, puis celui choisi : le suivant est souvent au même endroit. */
  placeId = '';
  /** Le nom proposé : celui de son modèle. */
  called = '';
  access: SensorAccess | null = null;

  private readonly http = inject(HttpClient);
  protected readonly park = inject(Park);
  protected readonly form = inject(NonNullableFormBuilder).group({ name: '', placeId: '' });

  ngOnInit(): void {
    this.form.setValue({
      name: this.sensor?.name ?? this.called.slice(0, 60),
      placeId: this.sensor?.placeId ?? (this.placeId || this.park.places()?.[0]?.id) ?? '',
    });
  }

  protected save(): Promise<void> {
    const body = this.form.getRawValue();
    return this.run(async () => {
      if (this.sensor) await firstValueFrom(this.http.put(`/api/sensors/${this.sensor.id}`, body));
      else [this.placeId, this.access] = [body.placeId, await firstValueFrom(this.http.post<SensorAccess>('/api/sensors', body))];
    });
  }
}

/** Ce qu'il faut recopier dans le capteur, montré une seule fois, et l'attente de son premier message. */
@Component({
  imports: [CopyField, DialogFrame, TranslatePipe],
  template: `
    <kiwibi-dialog
      [heading]="access.name" [label]="main()" [closeOnly]="renewed" [other]="renewed ? undefined : ('Ajouter le suivant' | translate)"
      (previous)="next = true; close()" (save)="read = heard() && !renewed; close()" (cancel)="close()"
    >
      <h3 class="h5">{{ 'À recopier dans le capteur' | translate }}</h3>
      <div class="d-grid gap-3">
        <kiwibi-copy fieldId="sensor-host" [label]="'Serveur' | translate" [value]="access.host" />
        <kiwibi-copy fieldId="sensor-port" [label]="'Port' | translate" [value]="'' + access.port" />
        <kiwibi-copy fieldId="sensor-user" [label]="userLabel()" [value]="access.userName" />
        <kiwibi-copy fieldId="sensor-password" [label]="'Mot de passe' | translate" [value]="access.password" />
      </div>
      <p class="kb-hint mt-3">
        {{ "Choisissez la liaison chiffrée (TLS), avec vérification du certificat. Le mot de passe n'est montré qu'une fois ; il ne sert qu'à ce capteur." | translate }}
      </p>
      <div class="d-flex align-items-center gap-3 py-2" role="status">
        @if (heard()) {
          <i class="bi bi-envelope-check fs-4 text-success" aria-hidden="true"></i>
          <strong>{{ 'Premier message reçu' | translate }}</strong>
        } @else {
          <span class="spinner-border spinner-border-sm flex-shrink-0" aria-hidden="true"></span>
          <span>
            <strong>{{ 'Kiwibi attend son premier message…' | translate }}</strong>
            <span class="d-block small text-secondary">{{ 'Un capteur sur pile peut mettre plusieurs minutes. Appuyez sur son bouton pour le réveiller.' | translate }}</span>
          </span>
        }
      </div>
      <p class="small text-secondary mb-0">
        {{ "Inutile d'attendre ici : ses messages sont gardés 7 jours, et vous pourrez vous en occuper plus tard." | translate }}
      </p>
    </kiwibi-dialog>
  `,
})
export class SensorAccessDialog extends DialogBase {
  access: SensorAccess = { id: '', name: '', host: '', port: 0, userName: '', password: '' };
  /** Un nouveau mot de passe, pas un nouveau capteur. */
  renewed = false;
  /** Ce qu'on fait ensuite : en ajouter un autre, ou lire ses messages. */
  next = false;
  read = false;

  protected readonly userLabel = computed(() => t("Nom d'utilisateur"));
  // Lu après l'ouverture de la fenêtre : « access » est alors posé.
  private readonly resource = httpResource<Sensor>(() => `/api/sensors/${this.access.id}`);
  private readonly received = computed(() => (this.resource.hasValue() ? this.resource.value().messages : null));
  /** Avec un nouveau mot de passe, les messages d'avant ne prouvent rien. Null : pas encore lus. */
  private readonly before = signal<number | null>(null);
  protected readonly heard = computed(() => this.before() !== null && (this.received() ?? 0) > this.before()!);

  protected readonly main = computed(() => (this.renewed ? t('Terminé') : this.heard() ? t('Voir ses messages') : t('Plus tard')));

  constructor() {
    super();
    refreshOnChange(reloader(this.resource), 1000);
    effect(() => {
      const received = this.received();
      if (received !== null && untracked(this.before) === null) this.before.set(this.renewed ? received : 0);
    });
  }
}

/** Coller un message d'après une notice, sans avoir le capteur. */
@Component({
  imports: [ReactiveFormsModule, DialogFrame, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="'Coller un exemple de message' | translate" [label]="'Ajouter' | translate" [busy]="busy()" [error]="error()" (save)="save()" (cancel)="close()">
      <p>{{ "Vous avez la notice du capteur, ou un message qu'il envoie ailleurs ? Collez-le ici : il se lira comme s'il venait de lui." | translate }}</p>
      <div [formGroup]="form">
        <label class="form-label" for="example-text">{{ 'Le message' | translate }}</label>
        <textarea id="example-text" class="form-control kb-code mb-3" rows="7" formControlName="text" spellcheck="false" autocapitalize="off"></textarea>
        <label class="form-label" for="example-topic">{{ 'Son adresse MQTT (facultatif)' | translate }}</label>
        <input id="example-topic" class="form-control kb-code" formControlName="topic" maxlength="500" spellcheck="false" autocapitalize="off" />
      </div>
    </kiwibi-dialog>
  `,
})
export class ExampleDialog extends DialogBase {
  sensorId = '';

  private readonly http = inject(HttpClient);
  protected readonly form = inject(NonNullableFormBuilder).group({ text: '', topic: '' });

  protected save(): Promise<void> {
    if (!this.form.value.text?.trim()) {
      this.error.set(t('Collez un message.'));
      return Promise.resolve();
    }
    return this.run(() => firstValueFrom(this.http.post(`/api/sensors/${this.sensorId}/examples`, this.form.getRawValue())));
  }
}
