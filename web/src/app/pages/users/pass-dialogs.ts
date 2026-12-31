import { HttpClient, httpResource } from '@angular/common/http';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { Catalog } from '../../core/catalog';
import { latest } from '../../core/latest';
import { Device } from '../../core/models';
import { Park } from '../../core/park';
import { MAX_DAYS, MAX_THINGS, PassLength, PassLink, PassSettings, endOf, lengths, longMoment, passAddress } from '../../core/passes';
import { Scenes, lookOf } from '../../core/scenes';
import { t } from '../../core/translation';
import { WallButtonChoice, WallWidget } from '../../core/walls';
import { CopyField } from '../../shared/copy-field';
import { DateTimeField } from '../../shared/date-time-field';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';
import { QrCode } from '../../shared/qr-code';
import { TimeField } from '../../shared/time-field';

interface Thing {
  key: string;
  icon: string;
  name: string;
  text: string;
  widget: WallWidget;
}

/** Donner un accès de passage : pour qui, quoi, jusqu'à quand. Après l'envoi, « link » contient son lien. */
@Component({
  imports: [DateTimeField, DialogFrame, FormsModule, TimeField, TranslatePipe],
  template: `
    <kiwibi-dialog
      [heading]="'Donner un accès' | translate" [label]="'Créer le lien' | translate" [busy]="busy()" [error]="error()"
      (save)="save()" (cancel)="close()"
    >
      <label class="form-label" for="pass-name">{{ 'Pour qui ?' | translate }}</label>
      <input
        id="pass-name" class="form-control mb-3" maxlength="40" autocomplete="off" [placeholder]="'Voisin, plombier…' | translate"
        [ngModel]="name()" (ngModelChange)="name.set($event)"
      />
      @if ((park.places() ?? []).length > 1) {
        <label class="form-label" for="pass-place">{{ 'Dans quel lieu ?' | translate }}</label>
        <select id="pass-place" class="form-select mb-3" [ngModel]="placeId()" (ngModelChange)="move($event)">
          @for (place of park.places() ?? []; track place.id) {
            <option [ngValue]="place.id">{{ place.name }}</option>
          }
        </select>
      }

      <fieldset class="mb-3">
        <legend class="form-label fs-6">{{ 'Ce que la personne pourra faire' | translate }}</legend>
        @if (things(); as all) {
          @for (group of all; track group.name) {
            <h3 class="kb-pass-group">{{ group.name }}</h3>
            <div class="kb-pass-things">
              @for (thing of group.things; track thing.key) {
                <label class="kb-pass-thing">
                  <i class="bi" [class]="thing.icon" aria-hidden="true"></i>
                  <span class="flex-grow-1"><strong>{{ thing.name }}</strong><small>{{ thing.text }}</small></span>
                  <input
                    type="checkbox" class="form-check-input" [attr.aria-label]="thing.name + ', ' + thing.text" [checked]="chosen().has(thing.key)"
                    [disabled]="full() && !chosen().has(thing.key)" (change)="toggle(thing.key)"
                  />
                </label>
              }
            </div>
          } @empty {
            <p class="text-secondary mb-0">{{ "Rien à confier ici pour l'instant : aucun appareil de ce lieu ne se commande ni ne mesure." | translate }}</p>
          }
          @if (full()) { <div class="form-text">{{ '{{count}} choses au plus.' | translate: { count: max } }}</div> }
        } @else {
          <p class="text-secondary mb-0">{{ 'Chargement…' | translate }}</p>
        }
      </fieldset>

      <fieldset class="mb-3">
        <legend class="form-label fs-6">{{ "Jusqu'à quand ?" | translate }}</legend>
        <div class="btn-group d-flex" role="group" [attr.aria-label]="'Durée' | translate">
          @for (one of lengths; track one.code) {
            <input type="radio" class="btn-check" name="pass-length" [id]="'pass-' + one.code" [checked]="length() === one.code" (change)="last(one.code)" />
            <label class="btn btn-outline-primary" [for]="'pass-' + one.code">{{ one.name | translate }}</label>
          }
        </div>
        @if (length() === 'dates') {
          <label class="form-label mt-3" for="pass-from">{{ 'Du' | translate }}</label>
          <kiwibi-date-time fieldId="pass-from" [timeLabel]="'début' | translate" [minDate]="today" [value]="from()" (valueChange)="from.set($event)" />
          <label class="form-label mt-3" for="pass-to">{{ 'Au' | translate }}</label>
          <kiwibi-date-time fieldId="pass-to" [timeLabel]="'fin' | translate" [minDate]="today" [value]="to()" (valueChange)="to.set($event)" />
          <div class="form-text">{{ '{{days}} jours au plus.' | translate: { days: maxDays } }}</div>
        } @else {
          <div class="form-text">{{ until() }}</div>
        }
      </fieldset>

      <div class="form-check form-switch mb-2">
        <input class="form-check-input" type="checkbox" role="switch" id="pass-hours" [ngModel]="hours()" (ngModelChange)="hours.set($event)" />
        <label class="form-check-label" for="pass-hours">{{ 'Seulement à certaines heures' | translate }}</label>
      </div>
      @if (hours()) {
        <div class="kb-pass-hours mb-3">
          <span>{{ 'De' | translate }}</span><kiwibi-time [label]="'Première heure' | translate" [ngModel]="hourFrom()" (ngModelChange)="hourFrom.set($event)" />
          <span>{{ 'à' | translate }}</span><kiwibi-time [label]="'Dernière heure' | translate" [ngModel]="hourTo()" (ngModelChange)="hourTo.set($event)" />
        </div>
      }
      <p class="kb-pass-note mb-0"><i class="bi bi-shield-check" aria-hidden="true"></i><span>{{
        "Un invité ne voit jamais de caméra ni de photo. Ne confiez pas ainsi une porte ou un appareil dangereux." | translate }}</span></p>
    </kiwibi-dialog>
  `,
})
export class GivePassDialog extends DialogBase implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly catalog = inject(Catalog);
  private readonly scenes = inject(Scenes);
  protected readonly park = inject(Park);

  /** Rempli quand l'accès est créé. */
  link: PassLink | null = null;

  protected readonly lengths = lengths;
  protected readonly max = MAX_THINGS;
  protected readonly maxDays = MAX_DAYS;
  protected readonly today = new Date();

  readonly name = signal('');
  protected readonly placeId = signal('');
  protected readonly chosen = signal<ReadonlySet<string>>(new Set());
  protected readonly full = computed(() => this.chosen().size >= MAX_THINGS);
  protected readonly length = signal<PassLength>('week');
  protected readonly from = signal<Date | null>(null);
  protected readonly to = signal<Date | null>(null);
  protected readonly hours = signal(false);
  protected readonly hourFrom = signal('08:00');
  protected readonly hourTo = signal('20:00');

  private readonly buttons = latest(httpResource<WallButtonChoice[]>(() => '/api/walls/buttons'));
  private readonly devices = latest(httpResource<Device[]>(() => '/api/map/devices'));

  protected readonly until = computed(() => {
    const length = this.length();
    return length === 'dates' ? '' : t("Jusqu'au {{when}}", { when: longMoment(endOf(length, this.today)) });
  });

  /** Ce que le lieu choisi permet de confier, par sorte. Null : pas encore lu. */
  protected readonly things = computed(() => {
    const [buttons, devices, scenes, place] = [this.buttons(), this.devices(), this.scenes.all(), this.placeId()];
    if (!buttons || !devices || !scenes) return null;
    const press: Thing[] = [];
    const watch: Thing[] = [];
    for (const b of buttons.filter((one) => one.placeId === place)) {
      const kind = b.element === null ? undefined : this.catalog.of(b.deviceId).kind(b.type);
      // Une porte ou un détecteur derrière une passerelle : il se regarde, il ne se commande pas.
      const reads = !!kind && !kind.orders.length;
      (reads ? watch : press).push({
        key: `b|${b.deviceId}|${b.type}|${b.element ?? ''}`, icon: reads ? 'bi-eye' : b.element === null ? 'bi-toggle-on' : 'bi-lightbulb',
        name: b.name, text: b.deviceName, widget: { kind: 'button', size: 1, deviceId: b.deviceId, type: b.type, element: b.element },
      });
    }
    for (const device of devices.filter((one) => one.placeId === place)) {
      const words = this.catalog.of(device.id);
      for (const value of device.latest) watch.push({
        key: `v|${device.id}|${value.metric}`, icon: 'bi-speedometer2', name: words.name(value.metric), text: device.name,
        widget: { kind: 'value', size: 1, deviceId: device.id, metric: value.metric },
      });
    }
    return [
      { name: t('À commander'), things: press },
      { name: t('Ambiances à lancer'), things: scenes.filter((s) => s.placeId === place).map((s): Thing => ({
        key: `s|${s.id}`, icon: lookOf(s.icon).icon, name: s.name, text: t('Ambiance'), widget: { kind: 'scene', size: 1, sceneId: s.id } })) },
      { name: t('À regarder'), things: watch },
    ].filter((group) => group.things.length);
  });

  ngOnInit(): void {
    this.placeId.set(this.park.places()?.[0]?.id ?? '');
  }

  /** Un autre lieu : ce qui était coché n'y est pas. */
  protected move(place: string): void {
    this.placeId.set(place);
    this.chosen.set(new Set());
  }

  protected toggle(key: string): void {
    this.error.set(null);
    this.chosen.update((now) => {
      const next = new Set(now);
      if (!next.delete(key)) next.add(key);
      return next;
    });
  }

  protected last(length: PassLength): void {
    this.length.set(length);
    if (length !== 'dates' || this.from()) return;
    this.from.set(new Date(new Date().setSeconds(0, 0)));
    this.to.set(endOf('week', new Date()));
  }

  protected save(): Promise<void> {
    const now = new Date();
    const length = this.length();
    const [from, to] = length === 'dates' ? [this.from(), this.to()] : [now, endOf(length, now)];
    const wrong = !this.name().trim() ? t('Dites pour qui est cet accès.')
      : !this.chosen().size ? t('Choisissez au moins une chose à confier.')
        : !from || !to ? t('Choisissez le début et la fin.')
          : this.hours() && (!this.hourFrom() || !this.hourTo()) ? t('Choisissez les deux heures.') : null;
    if (wrong) {
      this.error.set(wrong);
      return Promise.resolve();
    }
    return this.run(async () => {
      const things = (this.things() ?? []).flatMap((group) => group.things).filter((one) => this.chosen().has(one.key)).map((one) => one.widget);
      const settings: PassSettings = {
        name: this.name().trim(), placeId: this.placeId(), things, startsAt: from!.toISOString(), endsAt: to!.toISOString(),
        hourFrom: this.hours() ? this.hourFrom() : null, hourTo: this.hours() ? this.hourTo() : null,
        timeZone: Intl.DateTimeFormat().resolvedOptions().timeZone,
      };
      this.link = await firstValueFrom(this.http.post<PassLink>('/api/passes', settings));
    });
  }
}

/** Le lien d'un accès : montré une seule fois, à envoyer soi-même. */
@Component({
  imports: [CopyField, DialogFrame, QrCode, TranslatePipe],
  template: `
    <kiwibi-dialog
      [heading]="'Le lien de « {{name}} »' | translate: { name }" [label]="'Terminé' | translate" [closeOnly]="true" (save)="close()" (cancel)="close()"
    >
      <div class="text-center mb-3"><kiwibi-qr [text]="address()" [label]="'QR code à scanner' | translate" /></div>
      @if (shares) {
        <button type="button" class="btn btn-primary w-100 mb-3" (click)="share()"><i class="bi bi-share me-2" aria-hidden="true"></i>{{ 'Envoyer le lien' | translate }}</button>
      }
      <kiwibi-copy class="d-block mb-3" fieldId="pass-link" [label]="'Lien à envoyer' | translate" [value]="address()" />
      <p class="kb-pass-note mb-0"><i class="bi bi-phone" aria-hidden="true"></i><span>
        <strong>{{ 'Il ne marche que sur un seul téléphone' | translate }}</strong>{{ ", le premier qui touche « Ouvrir ». Il n'est montré qu'une fois ; vous pourrez en refaire un." | translate }}
      </span></p>
    </kiwibi-dialog>
  `,
})
export class PassLinkDialog extends DialogBase {
  name = '';
  link!: PassLink;

  protected readonly address = computed(() => passAddress(this.link.code));
  /** Le menu « Partager » du téléphone ; absent de la plupart des ordinateurs. */
  protected readonly shares = typeof navigator.share === 'function';

  protected async share(): Promise<void> {
    try {
      await navigator.share({ title: t('Accès de passage'), text: t('Voici un accès à quelques commandes de la maison. Ouvrez-le avec votre téléphone :'), url: this.address() });
    } catch {
      // Partage abandonné : le lien reste affiché.
    }
  }
}
