import { HttpClient } from '@angular/common/http';
import { NgTemplateOutlet } from '@angular/common';
import { Component, DOCUMENT, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { Catalog } from '../../core/catalog';
import { connectLink } from '../../core/connect';
import { Device, DeviceKey, Position } from '../../core/models';
import { Park } from '../../core/park';
import { Rooms } from '../../core/rooms';
import { CopyField } from '../../shared/copy-field';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';
import { PositionPicker } from '../../shared/position-picker';
import { QrCode } from '../../shared/qr-code';
import { TranslatePipe } from '@ngx-translate/core';
import { t } from '../../core/translation';

/** Ajouter ou modifier un appareil. Après un ajout, « key » contient sa clé. */
@Component({
  imports: [ReactiveFormsModule, DialogFrame, PositionPicker, TranslatePipe],
  template: `
    <kiwibi-dialog
      [heading]="device ? ('Modifier un appareil' | translate) : ('Ajouter un appareil' | translate)"
      [label]="device ? ('Enregistrer' | translate) : ('Ajouter' | translate)"
      [busy]="busy()" [error]="error()" (save)="save()" (cancel)="close()"
    >
      <div class="kb-dialog-columns" [formGroup]="form">
        <div>
          <label class="form-label" for="device-name">{{ 'Nom' | translate }}</label>
          <input id="device-name" class="form-control mb-3" formControlName="name" maxlength="60" />
          <label class="form-label" for="device-place">{{ 'Lieu' | translate }}</label>
          <select id="device-place" class="form-select" formControlName="placeId">
            @for (place of park.places(); track place.id) {
              <option [value]="place.id">{{ place.name }}</option>
            }
          </select>
          @if (choices().length) {
            <label class="form-label mt-3" for="device-room">{{ 'Pièce' | translate }}</label>
            <select id="device-room" class="form-select" formControlName="roomId">
              <option value="">{{ 'Sans affectation' | translate }}</option>
              @for (room of choices(); track room.id) {
                <option [value]="room.id">{{ room.name }}</option>
              }
            </select>
          }
          <label class="form-label mt-3" for="device-category">{{ 'Catégorie' | translate }}</label>
          <select id="device-category" class="form-select" formControlName="category" aria-describedby="device-category-help">
            <option value="">{{ 'Automatique' | translate }}</option>
            @for (category of catalog.categories(); track category.code) {
              <option [value]="category.code">{{ category.name }}</option>
            }
          </select>
          <div class="form-text" id="device-category-help">
            @if (announced) {
              {{ 'Annoncée par la carte.' | translate }}
            } @else {
              {{ "Son rôle principal, pour son icône. Automatique : d'après ce qu'il mesure et ce qu'il sait faire." | translate }}
            }
          </div>
          <div class="form-check mt-3">
            <input id="device-assistant" type="checkbox" class="form-check-input" formControlName="forAssistant" aria-describedby="device-assistant-help" />
            <label class="form-check-label" for="device-assistant">{{ "Utilisable par l'assistant" | translate }}</label>
            <div class="form-text" id="device-assistant-help">
              {{ "Décoché : l'assistant ne voit plus cet appareil, et rien de lui n'est lu pour le service d'IA. Les conversations déjà commencées gardent ce qui y a été dit." | translate }}
            </div>
          </div>
        </div>
        <kiwibi-position class="d-block" [(position)]="position" [fallback]="placePosition()" [clearLabel]="'Reprendre celle du lieu' | translate" />
      </div>
    </kiwibi-dialog>
  `,
})
export class DeviceDialog extends DialogBase implements OnInit {
  device: Device | null = null;
  key: DeviceKey | null = null;

  private readonly http = inject(HttpClient);
  protected readonly park = inject(Park);
  protected readonly catalog = inject(Catalog);
  private readonly destroyed = inject(DestroyRef);
  protected readonly form = inject(NonNullableFormBuilder).group({ name: '', placeId: '', roomId: '', category: '', forAssistant: true });
  protected readonly position = signal<Position | null>(null);
  private readonly placeId = toSignal(this.form.controls.placeId.valueChanges);
  private readonly rooms = inject(Rooms);
  /** Les pièces du lieu choisi. */
  protected readonly choices = computed(() => this.rooms.in(this.placeId()));
  protected readonly placePosition = computed(
    () => this.park.places()?.find((p) => p.id === this.placeId())?.position ?? null,
  );

  /** La catégorie que la carte annonce elle-même : elle l'emporte, le choix est alors grisé. */
  protected announced: string | null = null;

  ngOnInit(): void {
    this.announced = (this.device && this.catalog.contractOf(this.device.id)?.category) || null;
    this.position.set(this.device?.position ?? null);
    this.form.setValue({
      name: this.device?.name ?? '',
      placeId: this.device?.placeId ?? this.park.places()?.[0]?.id ?? '',
      roomId: this.device?.roomId ?? '',
      category: this.announced ?? this.device?.category ?? '',
      forAssistant: this.device?.forAssistant ?? true,
    });
    if (this.announced) this.form.controls.category.disable();
    // Une pièce est dans un lieu : en changer la fait perdre.
    this.form.controls.placeId.valueChanges.pipe(takeUntilDestroyed(this.destroyed))
      .subscribe((place) => this.form.controls.roomId.setValue(place === this.device?.placeId ? this.device.roomId ?? '' : ''));
  }

  protected save(): Promise<void> {
    return this.run(async () => {
      const { category, roomId, ...fields } = this.form.getRawValue();
      // Grisé, le choix ne change pas : celui d'avant reste gardé, pour le jour où la carte n'en annoncerait plus.
      const chosen = this.announced ? this.device?.category ?? null : category || null;
      const body = { ...fields, category: chosen, position: this.position() };
      const room = roomId || null;
      if (this.device) {
        await firstValueFrom(this.http.put(`/api/devices/${this.device.id}`, body));
        const before = body.placeId === this.device.placeId ? this.device.roomId : null;
        if (room !== before) await this.rooms.put(this.device.id, null, room);
      } else {
        this.key = await firstValueFrom(this.http.post<DeviceKey>('/api/devices', { ...body, roomId: room }));
      }
    });
  }
}

/** La clé d'un appareil, montrée une seule fois : le serveur n'en garde pas de copie lisible. */
@Component({
  imports: [NgTemplateOutlet, DialogFrame, CopyField, QrCode, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="keyHeading" [label]="doneLabel" [closeOnly]="true" (save)="close()" (cancel)="close()">
      @if (key.connection; as code) {
        <p>
          {{ 'Collez ce code dans la page de réglages de {{name}}.' | translate: { name } }}
          <strong>{{ 'Il ne sera plus affiché' | translate }}</strong>{{ " : s'il est perdu, il faudra changer la clé." | translate }}
        </p>
        <kiwibi-copy class="d-block mb-3" fieldId="key-connection" [label]="'Code de connexion' | translate" [value]="code" />
        @if (link(code); as address) {
          <div class="kb-scan mb-3">
            <kiwibi-qr [text]="address" [label]="'QR code à scanner' | translate" />
            <p class="small text-secondary mb-0">
              {{ "La page de réglages est ouverte sur un téléphone ? Scannez ce QR code avec son appareil photo : le code de connexion s'y affiche, prêt à être copié." | translate }}
            </p>
          </div>
        }
        <details>
          <summary>{{ "Saisir l'identifiant et la clé séparément" | translate }}</summary>
          <ng-container [ngTemplateOutlet]="parts" />
        </details>
      } @else {
        <p>
          {{ 'À recopier dans la page de réglages ou le programme de {{name}}.' | translate: { name } }}
          <strong>{{ 'Cette clé ne sera plus affichée' | translate }}</strong>{{ ' : si elle est perdue, il faudra en créer une autre.' | translate }}
        </p>
        <ng-container [ngTemplateOutlet]="parts" />
      }
      <ng-template #parts>
        <kiwibi-copy class="d-block my-3" fieldId="key-device" [label]="'Identifiant' | translate" [value]="key.deviceId" />
        <kiwibi-copy class="d-block" fieldId="key-value" [label]="'Clé' | translate" [value]="key.key" />
      </ng-template>
    </kiwibi-dialog>
  `,
})
export class KeyDialog extends DialogBase {
  name = '';
  key: DeviceKey = { deviceId: '', key: '', connection: null };

  private readonly origin = inject(DOCUMENT).location.origin;

  // Dans un modèle écrit en ligne, « l\\'appareil » échappe à `npm run i18n` : le titre est écrit ici.
  protected get keyHeading(): string {
    return t("Clé de l'appareil");
  }

  protected get doneLabel(): string {
    return this.key.connection ? t("J'ai copié le code") : t("J'ai copié la clé");
  }

  /** Ce que porte le QR code. Null si le code est trop long pour en faire un. */
  protected link(code: string): string | null {
    return connectLink(this.origin, code);
  }
}
