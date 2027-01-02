import { httpResource } from '@angular/common/http';
import { Component, computed, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { refreshOnChange, reloader } from '../../core/refresh';
import { Sensor, SensorAccess, basicHeader, messagesUrl } from '../../core/sensors';
import { CopyField } from '../../shared/copy-field';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';

type Server = 'chirpstack' | 'actility' | 'things';

/** Ce qu'il faut recopier dans un serveur LoRaWAN, montré une seule fois, et l'attente de son premier envoi. */
@Component({
  imports: [CopyField, DialogFrame, TranslatePipe],
  template: `
    <kiwibi-dialog
      [heading]="access.name" [label]="heard() && !renewed ? ('Voir ses capteurs' | translate) : renewed ? ('Terminé' | translate) : ('Plus tard' | translate)"
      [closeOnly]="true" (save)="read = heard() && !renewed; close()" (cancel)="close()"
    >
      <div class="kb-segments mb-3" role="group" [attr.aria-label]="'Votre serveur LoRaWAN' | translate">
        @for (one of servers; track one.code) {
          <button type="button" class="btn btn-plain" [class.active]="server() === one.code" [attr.aria-pressed]="server() === one.code" (click)="server.set(one.code)">{{ one.name }}</button>
        }
      </div>
      <ol class="ps-3 d-grid gap-3">
        @switch (server()) {
          @case ('chirpstack') {
            <li>{{ "Dans ChirpStack 4, ouvrez l'application de vos capteurs, puis « Integrations », et ajoutez « HTTP »." | translate }}</li>
            <li>{{ 'Choisissez le format JSON, pas Protobuf.' | translate }}</li>
            <li>
              {{ "Recopiez l'adresse où envoyer." | translate }}
              <div class="mt-2"><kiwibi-copy fieldId="relay-url" [label]="'Adresse' | translate" [value]="url()" /></div>
            </li>
            <li>{{ 'Ajoutez un en-tête, avec ce nom et cette valeur.' | translate }}<div class="mt-2 d-grid gap-3">
              <kiwibi-copy fieldId="relay-header" [label]="'Nom' | translate" value="Authorization" />
              <kiwibi-copy fieldId="relay-value" [label]="'Valeur' | translate" [value]="header()" />
            </div></li>
          }
          @case ('actility') {
            <li>{{ 'Dans ThingPark X IoT Flow, ouvrez « Connections », puis « Add Connection », et choisissez « HTTP ».' | translate }}</li>
            <li>
              {{ "Recopiez l'adresse dans « Destination URL »." | translate }}
              <div class="mt-2"><kiwibi-copy fieldId="relay-url" [label]="'Adresse' | translate" [value]="url()" /></div>
            </li>
            <li>{{ 'Sous « Headers », ajoutez une ligne avec ce nom et cette valeur.' | translate }}<div class="mt-2 d-grid gap-3">
              <kiwibi-copy fieldId="relay-header" [label]="'Nom' | translate" value="Authorization" />
              <kiwibi-copy fieldId="relay-value" [label]="'Valeur' | translate" [value]="header()" />
            </div></li>
            <li>{{ 'Dans « Advanced Settings », activez « Strict Mode » : sans lui, ce qui est envoyé pendant une coupure est perdu.' | translate }}</li>
          }
          @case ('things') {
            <li>{{ 'Dans votre application, ouvrez « Integrations », « Webhooks », « Add webhook », puis « Custom webhook ».' | translate }}</li>
            <li>{{ "Donnez-lui l'identifiant de votre choix, et gardez le format JSON." | translate }}</li>
            <li>
              {{ "Recopiez l'adresse dans « Base URL »." | translate }}
              <div class="mt-2"><kiwibi-copy fieldId="relay-url" [label]="'Adresse' | translate" [value]="url()" /></div>
            </li>
            <li>{{ 'Cochez « Request authentication », puis recopiez le nom et le mot de passe.' | translate }}<div class="mt-2 d-grid gap-3">
              <kiwibi-copy fieldId="relay-user" [label]="'Nom d\\'utilisateur' | translate" [value]="access.userName" />
              <kiwibi-copy fieldId="relay-password" [label]="'Mot de passe' | translate" [value]="access.password" />
            </div></li>
            <li>{{ 'Cochez « Uplink message », et laissez le reste vide.' | translate }}</li>
          }
        }
      </ol>
      <p class="kb-hint">
        <i class="bi bi-shield-lock" aria-hidden="true"></i>
        <span>{{ "Ce mot de passe ne sera plus montré. Pour que Kiwibi lise les valeurs, le décodeur de vos capteurs doit être réglé dans ce serveur." | translate }}</span>
      </p>
      <div class="d-flex align-items-center gap-3 py-2" role="status">
        @if (heard()) {
          <i class="bi bi-check-circle fs-4 text-success" aria-hidden="true"></i>
          <strong>{{ 'Premier envoi reçu' | translate }}</strong>
        } @else {
          <span class="spinner-border spinner-border-sm flex-shrink-0" aria-hidden="true"></span>
          <span>
            <strong>{{ 'Kiwibi attend son premier envoi…' | translate }}</strong>
            <span class="d-block small text-secondary">{{ "Il part quand un de vos capteurs envoie une mesure. Inutile d'attendre ici : chaque capteur apparaîtra seul dans « À qualifier »." | translate }}</span>
          </span>
        }
      </div>
    </kiwibi-dialog>
  `,
})
export class RelayAccessDialog extends DialogBase {
  access: SensorAccess = { id: '', name: '', host: '', port: 0, url: '', userName: '', password: '' };
  /** Un nouveau mot de passe, pas un nouveau serveur. */
  renewed = false;
  /** Ses capteurs sont là : les montrer. */
  read = false;

  private readonly opened = Date.now();
  protected readonly server = signal<Server>('chirpstack');
  protected readonly servers: { code: Server; name: string }[] = [
    { code: 'chirpstack', name: 'ChirpStack' }, { code: 'actility', name: 'Actility' }, { code: 'things', name: 'The Things Stack' },
  ];
  protected readonly url = computed(() => messagesUrl(this.access));
  protected readonly header = computed(() => basicHeader(this.access));
  private readonly resource = httpResource<Sensor>(() => `/api/sensors/${this.access.id}`);
  /** Avec un nouveau mot de passe, les envois d'avant ne prouvent rien. */
  protected readonly heard = computed(() => {
    const last = this.resource.hasValue() ? this.resource.value().lastMessageAt : null;
    return !!last && (!this.renewed || Date.parse(last) > this.opened);
  });

  constructor() {
    super();
    refreshOnChange(reloader(this.resource), 1000);
  }
}
