import { HttpClient } from '@angular/common/http';
import { Component, OnInit, computed, inject, input, model, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { errorMessage } from '../../core/errors';
import { t } from '../../core/translation';
import { CopyField } from '../../shared/copy-field';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';

/** Une adresse qui contient une clé, pour un appareil qui n'a qu'un champ « adresse » : la permettre, la changer, la retirer. */
@Component({
  selector: 'kiwibi-key-address',
  imports: [CopyField, TranslatePipe],
  host: { class: 'd-flex flex-column gap-3' },
  template: `
    <p class="mb-0">{{ "Certains appareils, comme les Shelly par leurs « actions », n'ont qu'un champ pour une adresse : ni nom, ni mot de passe. Kiwibi peut leur donner une adresse qui contient une clé." | translate }}</p>
    @if (address(); as given) {
      <kiwibi-copy fieldId="key-address" [label]="'Adresse avec clé' | translate" [value]="given" [lines]="2" [wrap]="true" />
      <p class="mb-0">{{ 'Ajoutez vos valeurs à la fin, avec les noms de votre choix :' | translate }} <code class="d-block text-break">?temperature=21.4&amp;humidity=48</code></p>
      <details>
        <summary>{{ 'Exemple pour un Shelly Plus H&T' | translate }}</summary>
        <p class="small text-secondary my-2">{{ "Dans son application, ajoutez une action sur l'humidité, et collez cette adresse. Le Shelly y met lui-même ses valeurs." | translate }}</p>
        <kiwibi-copy fieldId="key-shelly" [label]="'À recopier' | translate" [value]="shelly()" [lines]="3" [wrap]="true" />
      </details>
    } @else if (keyed()) {
      <p class="kb-hint mb-0" role="status"><i class="bi bi-check-circle" aria-hidden="true"></i><span>{{ "Son adresse avec clé est en service. Kiwibi n'en garde que l'empreinte : il ne peut plus la montrer." | translate }}</span></p>
      <p class="mb-0">{{ "Changée ou retirée, l'ancienne adresse cesse aussitôt de marcher. Son mot de passe ne change pas." | translate }}</p>
    }
    <p class="kb-hint mb-0">
      <i class="bi bi-exclamation-triangle" aria-hidden="true"></i>
      <span>{{ "Qui connaît cette adresse peut envoyer des mesures à la place de ce capteur, et rien d'autre. Ne la partagez pas. Elle n'est montrée qu'une fois." | translate }}</span>
    </p>
    @if (!address()) {
      <div class="d-flex flex-wrap gap-2">
        <button type="button" class="btn" [class]="keyed() ? 'btn-plain' : 'btn-primary'" [disabled]="busy()" (click)="create()">{{ keyed() ? ("Changer l'adresse" | translate) : ("Créer l'adresse" | translate) }}</button>
        @if (keyed()) { <button type="button" class="btn btn-outline-danger" [disabled]="busy()" (click)="remove()">{{ "Retirer l'adresse" | translate }}</button> }
      </div>
    }
    @if (error(); as problem) { <p class="text-danger mb-0" role="alert">{{ problem }}</p> }
  `,
})
export class KeyAddress {
  readonly sensorId = input.required<string>();
  /** Il en a déjà une. */
  readonly keyed = model(false);

  private readonly http = inject(HttpClient);
  protected readonly address = signal<string | null>(null);
  /** L'exemple de la documentation de Shelly (événement « humidity.change »). */
  protected readonly shelly = computed(() => `${this.address()}?hum=\${ev.rh}&temp=\${status["temperature:0"].tC}`);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  protected create(): Promise<void> {
    return this.send(true, async () => this.address.set((await firstValueFrom(this.http.post<{ address: string }>(this.path(), null))).address));
  }

  protected remove(): Promise<void> {
    return this.send(false, () => firstValueFrom(this.http.delete(this.path())));
  }

  private path(): string {
    return `/api/sensors/${this.sensorId()}/key`;
  }

  private async send(keyed: boolean, action: () => Promise<unknown>): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      await action();
      this.keyed.set(keyed);
    } catch (error) {
      this.error.set(errorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }
}

/** La même chose, depuis le menu d'un capteur. */
@Component({
  imports: [DialogFrame, KeyAddress, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="heading()" [label]="'Terminé' | translate" [closeOnly]="true" (save)="close()" (cancel)="close()">
      <kiwibi-key-address [sensorId]="sensor.id" [(keyed)]="keyed" />
    </kiwibi-dialog>
  `,
})
export class KeyDialog extends DialogBase implements OnInit {
  sensor = { id: '', name: '', keyed: false };
  protected readonly keyed = signal(false);
  protected readonly heading = computed(() => t('Adresse avec clé de {{name}}', { name: this.sensor.name }));

  ngOnInit(): void {
    this.keyed.set(this.sensor.keyed);
  }
}
