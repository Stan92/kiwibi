import { HttpClient } from '@angular/common/http';
import { Component, OnInit, computed, effect, inject, linkedSignal, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { Catalog } from '../../core/catalog';
import { HomeWay } from '../../core/guides';
import { Home, Homes, ZigbeeThing, addable, guessRoom } from '../../core/homes';
import { Park } from '../../core/park';
import { refreshOnChange } from '../../core/refresh';
import { Rooms } from '../../core/rooms';
import { SensorAccess } from '../../core/sensors';
import { mark, t } from '../../core/translation';
import { CopyField } from '../../shared/copy-field';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';

/** Relier un Zigbee2MQTT. Après l'ajout, « access » contient ce qu'il faut y recopier. */
@Component({
  imports: [ReactiveFormsModule, DialogFrame, RouterLink, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="'Relier Zigbee2MQTT' | translate" [label]="'Continuer' | translate" [busy]="busy()" [error]="error()" (save)="save()" (cancel)="close()">
      @if (!guided) {
        <p>{{ "Vous avez déjà Zigbee2MQTT chez vous ? Ses appareils entrent dans Kiwibi, et se commandent d'ici." | translate }}
          <a routerLink="/help/zigbee" (click)="close()">{{ "Pas encore ? Comment l'installer" | translate }}</a></p>
      }
      @for (one of waiting(); track one.id) {
        <div class="kb-well d-flex flex-wrap align-items-center gap-2 mb-3">
          <span class="flex-grow-1">{{ "« {{name}} » est déjà dans Kiwibi, mais ne s'est jamais connecté." | translate: { name: one.name } }}</span>
          <button type="button" class="btn btn-primary" [disabled]="busy()" (click)="resume(one)">{{ 'Le relier' | translate }}</button>
        </div>
      }
      @if (waiting().length) { <p>{{ "Ou ajoutez-en un autre, si vous en avez plusieurs." | translate }}</p> }
      <div [formGroup]="form">
        <label class="form-label" for="home-name">{{ 'Son nom' | translate }}</label>
        <input id="home-name" class="form-control mb-3" formControlName="name" maxlength="60" />
        <label class="form-label" for="home-place">{{ 'Où est-il ?' | translate }}</label>
        <select id="home-place" class="form-select" formControlName="placeId">
          @for (place of park.places(); track place.id) {
            <option [value]="place.id">{{ place.name }}</option>
          }
        </select>
      </div>
    </kiwibi-dialog>
  `,
})
export class HomeDialog extends DialogBase implements OnInit {
  access: SensorAccess | null = null;
  /** Ouverte depuis le guide : il a déjà tout expliqué. */
  guided = false;

  private readonly http = inject(HttpClient);
  private readonly homes = inject(Homes);
  protected readonly park = inject(Park);
  /** Ajoutés, puis laissés là : les reprendre, plutôt que d'en créer un de plus. */
  protected readonly waiting = computed(() => (this.homes.all() ?? []).filter((home) => !home.lastMessageAt && !home.suspended));
  protected readonly form = inject(NonNullableFormBuilder).group({ name: 'Zigbee2MQTT', placeId: '' });

  ngOnInit(): void {
    this.homes.reload();
    this.form.controls.placeId.setValue(this.park.places()?.[0]?.id ?? '');
  }

  /** Son mot de passe n'a été montré qu'une fois : il en faut un nouveau. */
  protected resume(home: Home): Promise<void> {
    return this.run(async () => (this.access = await firstValueFrom(this.http.post<SensorAccess>(`/api/sensors/${home.id}/password`, {}))));
  }

  protected save(): Promise<void> {
    return this.run(async () => (this.access = await firstValueFrom(this.http.post<SensorAccess>('/api/homes', this.form.getRawValue()))));
  }
}

/** Les réglages à recopier dans Zigbee2MQTT, montrés une seule fois, et l'attente de sa liaison. */
@Component({
  imports: [CopyField, DialogFrame, TranslatePipe],
  template: `
    <kiwibi-dialog
      [heading]="access.name" [label]="renewed ? ('Terminé' | translate) : ('Plus tard' | translate)" [closeOnly]="true" (save)="close()" (cancel)="close()"
    >
      @if (!way) {
      <div class="kb-segments mb-3" role="group" [attr.aria-label]="'Votre installation' | translate">
        <button type="button" class="btn btn-plain" [class.active]="!shared()" [attr.aria-pressed]="!shared()" (click)="shared.set(false)">{{ 'Zigbee2MQTT seul' | translate }}</button>
        <button type="button" class="btn btn-plain" [class.active]="shared()" [attr.aria-pressed]="shared()" (click)="shared.set(true)">{{ 'Avec Home Assistant' | translate }}</button>
      </div>
      }
      <ol class="ps-3 d-grid gap-3">
        @if (way === 'none') {
          <li>
            {{ 'Dans la fenêtre du petit ordinateur, ouvrez le fichier des réglages.' | translate }}
            <div class="mt-2"><kiwibi-copy fieldId="home-open" [label]="'À recopier' | translate" value="cd ~/zigbee && nano data/configuration.yaml" /></div>
          </li>
          <li>
            {{ "Collez ce texte tout en haut du fichier. S'il en contient déjà un, effacez d'abord l'ancien." | translate }}
            <div class="mt-2"><kiwibi-copy fieldId="home-settings" [label]="'Votre texte' | translate" [value]="settings()" [lines]="6" /></div>
          </li>
          <li>{{ 'Enregistrez avec Ctrl + O, puis Entrée. Sortez avec Ctrl + X.' | translate }}</li>
          <li>
            {{ 'Démarrez Zigbee2MQTT. La première fois, il se télécharge.' | translate }}
            <div class="mt-2"><kiwibi-copy fieldId="home-start" [label]="'À recopier, pour démarrer' | translate" value="chmod 600 data/configuration.yaml && docker compose up -d --force-recreate" [lines]="2" [wrap]="true" /></div>
          </li>
        } @else if (shared()) {
          <li>
            {{ 'Dans Home Assistant, créez le fichier /share/mosquitto/kiwibi.conf avec ce texte. Rien ne change dans Zigbee2MQTT.' | translate }}
            <div class="mt-2"><kiwibi-copy fieldId="home-settings" [label]="'À recopier' | translate" [value]="bridge()" [lines]="9" /></div>
          </li>
          <li>{{ 'Dans la configuration du module Mosquitto, mettez « active: true » sous « customize », puis redémarrez ce module.' | translate }}</li>
        } @else {
          <li>
            {{ 'Ouvrez le fichier configuration.yaml de Zigbee2MQTT, et remplacez sa partie « mqtt » par celle-ci.' | translate }}
            <div class="mt-2"><kiwibi-copy fieldId="home-settings" [label]="'À recopier' | translate" [value]="settings()" [lines]="6" /></div>
          </li>
          <li>{{ 'Redémarrez Zigbee2MQTT.' | translate }}</li>
        }
      </ol>
      <p class="kb-hint">
        <i class="bi bi-shield-lock" aria-hidden="true"></i>
        <span>{{ "La liaison est chiffrée, et il n'y a aucun port à ouvrir sur votre box. Ce mot de passe ne sera plus montré." | translate }}</span>
      </p>
      <div class="d-flex align-items-center gap-3 py-2" role="status">
        @if (linked()) {
          <i class="bi bi-check-circle fs-4 text-success" aria-hidden="true"></i>
          <strong>{{ 'Zigbee2MQTT est relié' | translate }}</strong>
        } @else {
          <span class="spinner-border spinner-border-sm flex-shrink-0" aria-hidden="true"></span>
          <span>
            <strong>{{ 'En attente de Zigbee2MQTT…' | translate }}</strong>
            <span class="d-block small text-secondary">{{ "La suite s'ouvre toute seule dès qu'il se connecte." | translate }}</span>
          </span>
        }
      </div>
    </kiwibi-dialog>
  `,
})
export class HomeAccessDialog extends DialogBase implements OnInit {
  access: SensorAccess = { id: '', name: '', host: '', port: 0, url: '', userName: '', password: '' };
  /** Un nouveau mot de passe, pas un nouveau Zigbee2MQTT. */
  renewed = false;
  /** Son installation, si le guide l'a déjà demandée. */
  way?: HomeWay;
  /** Il s'est connecté pendant que cette fenêtre était ouverte. */
  arrived = false;

  private readonly homes = inject(Homes);
  private readonly opened = Date.now();
  protected readonly settings = computed(() => {
    const { host, port, userName, password } = this.access;
    return `mqtt:\n  server: mqtts://${host}:${port}\n  user: ${userName}\n  password: ${password}\navailability:\n  enabled: true`;
  });
  /** Zigbee2MQTT parle déjà au serveur MQTT de la maison : c'est ce serveur qui se relie, et Home Assistant garde tout. */
  protected readonly shared = signal(false);
  protected readonly bridge = computed(() => {
    const { host, port, userName, password } = this.access;
    return ['connection kiwibi', `address ${host}:${port}`, 'bridge_tls_use_os_certs true', `remote_username ${userName}`, `remote_password ${password}`,
      'notifications false', 'try_private false', 'topic zigbee2mqtt/# out 1', 'topic zigbee2mqtt/+/set in 1'].join('\n') + '\n';
  });
  /** Avec un nouveau mot de passe, l'ancienne liaison ne prouve rien : il faut un message d'après. */
  protected readonly linked = computed(() => {
    const home = this.homes.all()?.find((h) => h.id === this.access.id);
    return !!home?.online && home.listed && (!this.renewed || Date.parse(home.lastMessageAt ?? '') > this.opened);
  });

  constructor() {
    super();
    refreshOnChange(this.homes.reload, 1000);
    effect(() => {
      if (!this.linked() || this.renewed || this.arrived) return;
      this.arrived = true;
      this.close();
    });
  }

  ngOnInit(): void {
    this.shared.set(this.way === 'assistant');
  }
}

/** Les appareils d'un Zigbee2MQTT : on coche ceux qui entrent dans Kiwibi, et où ils sont. */
@Component({
  imports: [DialogFrame, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="home.name" [label]="label()" [busy]="busy() || !chosen().length" [error]="error()" [other]="'Plus tard' | translate" (previous)="close()" (save)="save()" (cancel)="close()">
      @if (offered().length) {
        <p>{{ 'Décochez ceux que vous ne voulez pas. Rien ne change dans Zigbee2MQTT.' | translate }}</p>
        <label class="form-label" for="things-place">{{ 'Lieu' | translate }}</label>
        <select id="things-place" class="form-select mb-3" [value]="placeId()" (change)="placeId.set($any($event.target).value)">
          @for (place of park.places(); track place.id) {
            <option [value]="place.id" [selected]="place.id === placeId()">{{ place.name }}</option>
          }
        </select>
      } @else {
        <p>{{ 'Tous ses appareils sont déjà dans Kiwibi.' | translate }}</p>
      }
      <ul class="list-unstyled mb-0 kb-things">
        @for (row of rows(); track row.thing.ieee) {
          <li>
            <input class="form-check-input" type="checkbox" [id]="'thing-' + row.thing.ieee" [checked]="row.on" (change)="toggle(row.thing.ieee)" />
            <span class="kb-kind" [class]="row.thing.kind.color"><i class="bi" [class]="row.thing.kind.icon" aria-hidden="true"></i></span>
            <label class="kb-shrink" [for]="'thing-' + row.thing.ieee">
              <strong class="d-block text-break">{{ row.thing.name }}</strong>
              <span class="small text-secondary">{{ row.detail }}</span>
            </label>
            @if (rooms().length) {
              <select class="form-select form-select-sm" [attr.aria-label]="row.where" [disabled]="!row.on" (change)="put(row.thing.ieee, $any($event.target).value)">
                <option value="" [selected]="!row.room">{{ 'Sans affectation' | translate }}</option>
                @for (room of rooms(); track room.id) {
                  <option [value]="room.id" [selected]="room.id === row.room">{{ room.name }}</option>
                }
              </select>
            }
          </li>
        }
        @for (row of refused(); track row.thing.ieee) {
          <li class="text-secondary">
            <span class="kb-kind other"><i class="bi" [class]="row.icon" aria-hidden="true"></i></span>
            <span class="kb-shrink"><strong class="d-block text-break">{{ row.thing.name }}</strong><span class="small">{{ row.why | translate }}</span></span>
          </li>
        }
      </ul>
    </kiwibi-dialog>
  `,
})
export class HomeDevicesDialog extends DialogBase implements OnInit {
  home!: Home;

  private readonly http = inject(HttpClient);
  private readonly homes = inject(Homes);
  private readonly catalog = inject(Catalog);
  private readonly places = inject(Rooms);
  protected readonly park = inject(Park);

  // La liste vit : un appareil peut arriver pendant que la fenêtre est ouverte. « home » n'est posé qu'après l'ouverture.
  private readonly now = computed(() => this.homes.all()?.find((h) => h.id === this.home.id) ?? this.home);
  protected readonly offered = computed(() => addable(this.now()));
  protected readonly placeId = linkedSignal(() => this.home.placeId);
  protected readonly rooms = computed(() => this.places.in(this.placeId()));
  private readonly off = signal<ReadonlySet<string>>(new Set());
  /** Ce que la personne a choisi ; sinon, la pièce devinée. Un autre lieu a d'autres pièces. */
  private readonly picked = linkedSignal<string, Record<string, string>>({ source: this.placeId, computation: () => ({}) });
  protected readonly rows = computed(() => this.offered().map((thing) => ({
    thing, on: !this.off().has(thing.ieee), room: this.picked()[thing.ieee] ?? guessRoom(thing.name, this.rooms()),
    detail: [this.catalog.categoryName(thing.kind.category), [thing.vendor, thing.model].filter(Boolean).join(' ')].filter(Boolean).join(' · '),
    where: t('Pièce de {{name}}', { name: thing.name }),
  })));
  protected readonly chosen = computed(() => this.rows().filter((row) => row.on));
  protected readonly refused = computed(() => this.now().devices.filter((d) => d.limit !== 'none' && !d.gone).map((thing) => ({ thing, ...limits[thing.limit as keyof typeof limits] })));
  protected readonly label = computed(() => {
    const count = this.chosen().length;
    return count === 1 ? t('Ajouter 1 appareil') : t('Ajouter {{count}} appareils', { count });
  });

  constructor() {
    super();
    refreshOnChange(this.homes.reload, 1000);
  }

  ngOnInit(): void {
    this.homes.see(this.home);
  }

  protected toggle(ieee: string): void {
    this.off.update((off) => {
      const next = new Set(off);
      if (!next.delete(ieee)) next.add(ieee);
      return next;
    });
  }

  protected put(ieee: string, room: string): void {
    this.picked.update((all) => ({ ...all, [ieee]: room }));
  }

  protected save(): Promise<void> {
    const devices = this.chosen().map(({ thing, room }: { thing: ZigbeeThing; room: string }) => ({ ieee: thing.ieee, placeId: this.placeId(), roomId: room || null }));
    return this.run(() => firstValueFrom(this.http.post(`/api/homes/${this.home.id}/devices`, { devices })));
  }
}

const limits = {
  refused: { icon: 'bi-lock', why: mark('Kiwibi ne commande ni les serrures ni les alarmes.') },
  unsupported: { icon: 'bi-question-lg', why: mark('Zigbee2MQTT ne reconnaît pas ce modèle.') },
  unknown: { icon: 'bi-dash-circle', why: mark('Kiwibi ne sait pas encore lire cet appareil.') },
};
