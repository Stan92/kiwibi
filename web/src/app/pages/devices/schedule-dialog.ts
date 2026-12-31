import { HttpClient } from '@angular/common/http';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { Values, groupOrders, summary, weekDays } from '../../core/catalog';
import { Device } from '../../core/models';
import { RoomTarget, Rooms } from '../../core/rooms';
import { lightsOrder, lightsText, sceneOrder, sceneText } from '../../core/scenarios';
import { Scenes } from '../../core/scenes';
import { Schedule, everyDay, localZone, offsetChoices, timetableText } from '../../core/schedules';
import { SunEvent } from '../../core/sun';
import { t } from '../../core/translation';
import { Target, orderOf, targetFor, valuesFor } from '../../core/targets';
import { PageError } from '../../core/errors';
import { DialogBase } from '../../shared/dialog-base';
import { DateField } from '../../shared/date-field';
import { DialogFrame } from '../../shared/dialog-frame';
import { Aim, RoomFields, firstAim, roomLights } from '../../shared/room-fields';
import { SunNote } from '../../shared/sun-note';
import { TimeField } from '../../shared/time-field';
import { OrderFields } from './order-fields';
import { TranslatePipe } from '@ngx-translate/core';

type PlannedDevice = Pick<Device, 'id' | 'state' | 'elements' | 'placeId'>;

export interface ScheduleChoice {
  device: PlannedDevice;
  name: string;
  targets: Target[];
}

/** Programmer une commande, ou modifier ce qui l'est déjà : laquelle, avec quelles valeurs, et quand. */
@Component({
  imports: [DateField, DialogFrame, FormsModule, OrderFields, RoomFields, SunNote, TimeField, TranslatePipe],
  template: `
    <kiwibi-dialog
      [heading]="schedule ? ('Modifier une programmation' | translate) : ('Programmer une commande' | translate)"
      [label]="schedule ? ('Enregistrer' | translate) : ('Programmer' | translate)"
      [busy]="busy()" [error]="error()" (save)="save()" (cancel)="close()"
    >
      <div class="d-grid gap-3">
        @if (schedule?.room || schedule?.scene || (choices.length && (lights()?.length || scenes.all()?.length))) {
          <kiwibi-room-fields [lights]="lights() ?? []" [choosable]="!schedule" [aim]="aim()" (aimChange)="asked.set($event)" [(room)]="room" [(data)]="turn" [(scene)]="scene" />
        }
        @if (aim() === 'device') {
        @if (choices.length > 1) {
          <div>
            <label class="form-label" for="schedule-device">{{ 'Appareil' | translate }}</label>
            <select #which id="schedule-device" class="form-select" (change)="pick(choices[+which.value])">
              @for (one of choices; track one.device.id; let i = $index) {
                <option [value]="i" [selected]="one.device === card()">{{ one.name }}</option>
              }
            </select>
          </div>
        }
        @if (aims().length > 1) {
          <div>
            <label class="form-label" for="schedule-target">{{ choices.length > 1 ? ('Que commander ?' | translate) : ('Appareil' | translate) }}</label>
            <select #aim id="schedule-target" class="form-select" (change)="aimAt(+aim.value)">
              @for (one of aims(); track $index; let i = $index) {
                <option [value]="i" [selected]="one === target()">{{ one.name }}</option>
              }
            </select>
          </div>
        }
        <div>
          <label class="form-label" for="schedule-order">{{ 'Commande' | translate }}</label>
          <select #list id="schedule-order" class="form-select" (change)="choose(list.value)">
            @for (group of groups(); track group.name) {
              <optgroup [label]="group.name">
                @for (one of group.orders; track one.code) {
                  <option [value]="one.code" [selected]="one.code === code()">{{ one.name }}</option>
                }
              </optgroup>
            }
          </select>
        </div>
        @if (order(); as chosen) {
          <kiwibi-order-fields prefix="schedule" [order]="chosen" [(values)]="values" />
        }
        }
        <div>
          <div class="form-label" id="schedule-when">{{ 'Quand ?' | translate }}</div>
          <div class="btn-group w-100" role="group" aria-labelledby="schedule-when">
            <button type="button" class="btn btn-plain px-1" [class.active]="!sun()" [attr.aria-pressed]="!sun()" (click)="sun.set(null)">{{ 'À une heure' | translate }}</button>
            <button type="button" class="btn btn-plain px-1" [class.active]="sun() === 'rise'" [attr.aria-pressed]="sun() === 'rise'" (click)="sun.set('rise')"><i class="bi bi-sunrise me-1" aria-hidden="true"></i>{{ 'Au lever du soleil' | translate }}</button>
            <button type="button" class="btn btn-plain px-1" [class.active]="sun() === 'set'" [attr.aria-pressed]="sun() === 'set'" (click)="sun.set('set')"><i class="bi bi-sunset me-1" aria-hidden="true"></i>{{ 'Au coucher du soleil' | translate }}</button>
          </div>
        </div>
        <div>
          <div class="form-label" id="schedule-repeat">{{ 'Répétition' | translate }}</div>
          <div class="btn-group w-100" role="group" aria-labelledby="schedule-repeat">
            <button type="button" class="btn btn-plain" [class.active]="!repeats()" [attr.aria-pressed]="!repeats()" (click)="repeats.set(false)">{{ 'Une seule fois' | translate }}</button>
            <button type="button" class="btn btn-plain" [class.active]="repeats()" [attr.aria-pressed]="repeats()" (click)="repeats.set(true)">{{ 'Chaque semaine' | translate }}</button>
          </div>
        </div>
        @if (repeats()) {
          <div>
            <div class="form-label" id="schedule-days">{{ 'Jours' | translate }}</div>
            <div class="btn-group btn-group-sm w-100" role="group" aria-labelledby="schedule-days">
              @for (day of weekDays; track day; let i = $index) {
                <button
                  type="button" class="btn btn-plain px-0" [class.active]="days().includes('' + (i + 1))"
                  [attr.aria-pressed]="days().includes('' + (i + 1))" (click)="toggle('' + (i + 1))"
                >{{ day | translate }}</button>
              }
            </div>
          </div>
        }
        <div class="row g-3">
          @if (!repeats()) {
            <div class="col-7">
              <label class="form-label" for="schedule-date">{{ 'Jour' | translate }}</label>
              <kiwibi-date fieldId="schedule-date" [minDate]="firstDay" [(value)]="date" />
            </div>
          }
          @if (!sun()) {
            <div class="col-5">
              <span class="form-label d-block" aria-hidden="true">{{ 'Heure' | translate }}</span>
              <kiwibi-time [label]="'Heure' | translate" [ngModel]="time()" (ngModelChange)="time.set($event)" />
            </div>
          }
        </div>
        @if (sun(); as event) {
          <div>
            <label class="form-label" for="schedule-offset">{{ 'Décalage' | translate }}</label>
            <select #shift id="schedule-offset" class="form-select" (change)="offset.set(+shift.value)">
              @for (one of offsets(); track one.minutes) {
                <option [value]="one.minutes" [selected]="one.minutes === offset()">{{ one.name }}</option>
              }
            </select>
          </div>
          @if (site(); as place) {
          <kiwibi-sun-note [place]="place" [time]="{ event, offset: offset() }" [date]="repeats() ? null : date()" [days]="days()" [timeZone]="zone" />
          }
        }
        <p class="form-text mt-0 mb-0">
          @if (aim() === 'room') {
            {{ "À l'heure dite, Kiwibi regarde quelles lumières sont dans la pièce. Une lumière injoignable n'arrête pas les autres." | translate }}
          } @else if (aim() === 'scene') {
            {{ "Ce qui est déjà comme il faut n'est pas touché. Un appareil injoignable n'arrête pas les autres." | translate }}
          } @else {
            {{ "Si l'appareil est hors ligne à l'heure dite, Kiwibi réessaie pendant 10 minutes, puis abandonne et vous prévient." | translate }}
          }
        </p>
      </div>
    </kiwibi-dialog>
  `,
})
export class ScheduleDialog extends DialogBase implements OnInit {
  device!: PlannedDevice;
  /** Lui et ses éléments (ses ampoules), avec leurs commandes qui se programment. */
  targets: Target[] = [];
  /** À la place des deux précédents, avec le choix d'une pièce ou d'une ambiance : l'appareil se choisit dans la fenêtre. */
  choices: ScheduleChoice[] = [];
  /** Null : une nouvelle. */
  schedule: Schedule | null = null;
  /** Une fois la commande programmée : ce qui partira, et quand. */
  text = '';

  private readonly http = inject(HttpClient);
  private readonly rooms = inject(Rooms);
  protected readonly scenes = inject(Scenes);

  protected readonly weekDays = weekDays;
  protected readonly today = new Date().toLocaleDateString('sv-SE');   // « 2026-12-24 », à l'heure de ce navigateur
  protected readonly firstDay = new Date(new Date().setHours(0, 0, 0, 0));
  protected readonly lights = roomLights();
  /** Choisi à la main ; sinon, « Une pièce » pour qui a rangé ses lumières et part de « Créer ». */
  protected readonly asked = signal<Aim | null>(null);
  protected readonly aim = computed<Aim>(() => this.asked() ?? (this.choices.length ? firstAim(this.lights()) : 'device'));
  protected readonly room = signal<RoomTarget | null>(null);
  protected readonly turn = signal<Values>({});
  protected readonly scene = signal<string | null>(null);
  /** Le lieu dont on suit le soleil. */
  protected readonly site = computed(() => (this.aim() === 'room' ? this.room()?.placeId : this.aim() === 'scene' ? this.scenes.find(this.scene())?.placeId : this.card().placeId));
  protected readonly card = signal<PlannedDevice>(null!);   // donné à l'ouverture, sauf pour une pièce ou une ambiance
  protected readonly aims = signal<Target[]>([]);
  protected readonly target = signal<Target | undefined>(undefined);
  protected readonly groups = computed(() => groupOrders(this.target()?.orders ?? []));

  protected readonly code = signal('');
  protected readonly order = computed(() => orderOf(this.target(), this.code(), this.card().state));
  protected readonly values = signal<Values>({});
  protected readonly repeats = signal(true);
  protected readonly days = signal(everyDay);
  protected readonly date = signal(this.today);
  protected readonly time = signal('');
  /** Le lever ou le coucher du soleil, à la place d'une heure. */
  protected readonly sun = signal<SunEvent | null>(null);
  protected readonly offset = signal(0);
  protected zone = localZone();
  protected readonly offsets = computed(() => offsetChoices(this.offset()));

  ngOnInit(): void {
    const known = this.schedule;
    if (known?.scene) {
      this.asked.set('scene');
      this.scene.set(known.scene);
      return this.when(known);
    }
    if (known?.room) {
      this.asked.set('room');
      this.room.set(known.room);
      this.turn.set(known.data);
      return this.when(known);
    }
    this.pick(this.choices[0] ?? { device: this.device, targets: this.targets });
    const aimed = known ? this.targets.indexOf(targetFor(this.targets, known.type, known.data)!) : 0;
    if (aimed > 0) this.aimAt(aimed);
    if (!known) return;
    // Son ampoule n'est plus là : la fenêtre en propose une autre, sans ses anciennes valeurs.
    if (aimed >= 0) {
      this.choose(known.type);
      this.values.update((values) => ({ ...values, ...known.data }));
    }
    this.when(known);
  }

  /** Reprend le jour et l'heure de ce qui est déjà programmé. */
  private when(known: Schedule): void {
    this.repeats.set(!known.date);
    if (known.date) this.date.set(known.date);
    else this.days.set(known.days);
    if (!known.sun) this.time.set(known.time);
    this.sun.set(known.sun ?? null);
    this.offset.set(known.sunOffset ?? 0);
    this.zone = known.timeZone;
  }

  protected pick({ device, targets }: Pick<ScheduleChoice, 'device' | 'targets'>): void {
    this.card.set(device);
    this.aims.set(targets);
    this.aimAt(0);
  }

  protected aimAt(index: number): void {
    this.target.set(this.aims()[index]);
    this.choose(this.groups()[0]?.orders[0]?.code ?? '');
  }

  protected choose(code: string): void {
    this.code.set(code);
    const order = this.order();
    this.values.set(order ? valuesFor(this.target()!, order, this.card()) : {});
  }

  protected toggle(day: string): void {
    this.days.update((days) => (days.includes(day) ? days.replace(day, '') : [...days, day].sort().join('')));
  }

  protected save(): Promise<void> {
    return this.run(async () => {
      const [aim, target, scene] = [this.aim(), this.room(), this.scenes.find(this.scene())];
      if (aim === 'room' && !target) throw new PageError(t('Choisissez une pièce.'));
      if (aim === 'scene' && !scene) throw new PageError(t('Choisissez une ambiance.'));
      const body = {
        ...(aim === 'room' ? { type: lightsOrder, data: this.turn(), room: target } : aim === 'scene' ? { type: sceneOrder, data: {}, scene: scene!.id }
          : { type: this.code(), data: this.values() }),
        time: this.time(), timeZone: this.zone, sun: this.sun(), sunOffset: this.sun() ? this.offset() : 0,
        date: this.repeats() ? null : this.date(), days: this.repeats() ? this.days() : null,
      };
      const when = timetableText({ ...body, days: body.days ?? '' });
      this.text = aim === 'scene' ? `${sceneText(scene!.name)}. ${when}` : aim === 'room' ? `${lightsText(this.turn(), this.rooms.nameOf(target!) ?? '')}. ${when}`
        : t('{{target}} : {{what}}', { target: this.target()!.name, what: `${summary(this.order()!, this.values()) || this.order()!.name}. ${when}` });
      return firstValueFrom(this.schedule
        ? this.http.put(`/api/schedules/${this.schedule.id}`, body)
        : this.http.post(aim !== 'device' ? '/api/schedules' : `/api/devices/${encodeURIComponent(this.card().id)}/schedules`, body));
    });
  }
}
