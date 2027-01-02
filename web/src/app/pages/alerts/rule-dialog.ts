import { HttpClient, httpResource } from '@angular/common/http';
import { Component, OnInit, computed, effect, inject, linkedSignal, signal, untracked, viewChild } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { firstValueFrom, map } from 'rxjs';
import { AlertKind, AlertRule, Comparison, RuleDraft, batteryNotice, batteryNotices, changeSpans, delayText, ruleText } from '../../core/alerts';
import { Catalog, DeviceReports, Signal } from '../../core/catalog';
import { label } from '../../core/elements';
import { PageError } from '../../core/errors';
import { latest } from '../../core/latest';
import { Device } from '../../core/models';
import { HouseMode, Modes } from '../../core/modes';
import { Park } from '../../core/park';
import { Rooms, iconOfRoom } from '../../core/rooms';
import { SilenceDraft, firstSilence, firstSilenceMinutes } from '../../core/silence';
import { TranslatePipe } from '@ngx-translate/core';
import { mark, t } from '../../core/translation';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';
import { ModeChips } from '../../shared/mode-chips';
import { RecentChange } from '../../shared/recent-change';
import { RecentValues } from '../../shared/recent-values';
import { SilenceFields } from './silence-fields';

/** Ce que la règle regarde. */
type Aim = 'place' | 'room' | 'device';

const aims: { code: Aim; name: string; icon: string }[] = [
  { code: 'place', name: mark('Tout le lieu'), icon: 'bi-geo-alt' },
  { code: 'room', name: mark('Une pièce'), icon: 'bi-house' },
  { code: 'device', name: mark('Un appareil'), icon: 'bi-cpu' },
];

/** Ce dont on peut être prévenu, dit comme on y pense. */
const kinds: { code: AlertKind; name: string; example: string; icon: string }[] = [
  { code: 'measure', name: mark('Une mesure dépasse une valeur'), example: mark('La cave au-dessus de 80 %'), icon: 'bi-thermometer-half' },
  { code: 'change', name: mark('Une mesure change vite'), example: mark('Le congélateur prend 3 °C en une heure'), icon: 'bi-graph-up-arrow' },
  { code: 'event', name: mark('Quelque chose arrive'), example: mark('Un mouvement, une personne'), icon: 'bi-lightning-charge' },
  { code: 'state', name: mark('Quelque chose dure trop'), example: mark('La porte reste ouverte'), icon: 'bi-hourglass-split' },
  { code: 'offline', name: mark('Un appareil ne répond plus'), example: mark('Depuis plus de 10 minutes'), icon: 'bi-wifi-off' },
  { code: 'online', name: mark('Un appareil revient'), example: mark('Après une absence'), icon: 'bi-wifi' },
  { code: 'battery', name: mark('Une batterie sera bientôt vide'), example: mark('La montre, 2 heures avant'), icon: 'bi-battery-half' },
  { code: 'silence', name: mark('Aucun signe'), example: mark('Rien ne bouge chez un proche'), icon: 'bi-person-heart' },
];

/** En minutes : le temps qu'un problème doit durer, sauf autre choix. */
const usualWait = 10;

/** Ajouter ou modifier une règle. Elle vaut pour un lieu, une de ses pièces, ou l'appareil donné dans « device ». */
@Component({
  imports: [ReactiveFormsModule, DialogFrame, ModeChips, RecentChange, RecentValues, SilenceFields, TranslatePipe],
  template: `
    <kiwibi-dialog
      [heading]="submit ? ('Modifier la proposition' | translate) : rule ? ('Modifier une règle' | translate) : ('Ajouter une règle' | translate)"
      [label]="submit ? ('Créer la règle' | translate) : rule ? ('Enregistrer' | translate) : ('Ajouter' | translate)"
      [busy]="busy()" [error]="error()" (save)="save()" (cancel)="close()"
    >
      <div [formGroup]="form">
        <label class="form-label" for="rule-name">{{ 'Nom (facultatif)' | translate }}</label>
        <input id="rule-name" class="form-control mb-3" formControlName="name" maxlength="60" [placeholder]="'Cave trop humide, congélateur en panne…' | translate" />

        @if (fixed; as name) {
          <p class="mb-3"><span class="form-label d-block">{{ 'Appareil surveillé' | translate }}</span>{{ name }}</p>
        } @else {
          <label class="form-label" for="rule-place">{{ 'Lieu surveillé' | translate }}</label>
          <select id="rule-place" class="form-select" formControlName="placeId" [attr.aria-describedby]="aim() === 'place' ? 'rule-place-help' : null">
            @for (place of park.places(); track place.id) {
              <option [value]="place.id">{{ place.name }}</option>
            }
          </select>
          @if (aims().length > 1) {
            <div class="form-label mt-3" id="rule-aim-title">{{ 'Quels appareils ?' | translate }}</div>
            <div class="btn-group w-100" role="group" aria-labelledby="rule-aim-title">
              @for (one of aims(); track one.code) {
                <button type="button" class="btn btn-plain" [class.active]="aim() === one.code" [attr.aria-pressed]="aim() === one.code" (click)="asked.set(one.code)">
                  <i class="bi me-1" [class]="one.icon" aria-hidden="true"></i>{{ one.name | translate }}
                </button>
              }
            </div>
          }
          @switch (aim()) {
            @case ('room') {
              <div class="kb-chips mt-3" role="group" [attr.aria-label]="'Pièce surveillée' | translate">
                @for (one of rooms.in(placeId()); track one.id) {
                  <button type="button" class="btn btn-plain btn-sm" [class.active]="one.id === room()" [attr.aria-pressed]="one.id === room()" (click)="room.set(one.id)">
                    <i class="bi me-1" [class]="iconOfRoom(one)" aria-hidden="true"></i>{{ one.name }}
                  </button>
                }
              </div>
              <div class="form-text mb-3">@if (kind() === 'silence') { {{ 'Un signe dans cette pièce seulement compte : choisissez plutôt tout le lieu pour veiller sur une personne.' | translate }} } @else { {{ 'Un appareil rangé dans cette pièce plus tard sera surveillé aussi.' | translate }} }</div>
            }
            @case ('device') {
              <select class="form-select mt-3 mb-3" formControlName="deviceId" [attr.aria-label]="'Appareil surveillé' | translate">
                @for (one of here(); track one.id) {
                  <option [value]="one.id">{{ one.name }}</option>
                }
              </select>
            }
            @default {
              <div class="form-text mb-3" id="rule-place-help">
                @if (kind() === 'silence') { {{ 'Un seul signe, où que ce soit dans ce lieu, suffit à rassurer.' | translate }} }
                @else if (narrow()) { {{ 'La règle vaut pour tous les appareils du lieu, et ceux ajoutés plus tard.' | translate }} }
                @else { {{ 'La règle vaut pour tous les appareils du lieu. Pour un seul, créez-la depuis sa page, onglet « Alertes ».' | translate }} }
              </div>
            }
          }
        }

        <div class="form-label" id="rule-kind-title">{{ 'De quoi voulez-vous être prévenu ?' | translate }}</div>
        <div class="kb-kinds mb-3" role="group" aria-labelledby="rule-kind-title" [attr.aria-busy]="!ready()">
          @for (one of kinds(); track one.code) {
            <button
              type="button" class="btn btn-plain" [class.active]="kind() === one.code" [attr.aria-pressed]="kind() === one.code" [attr.aria-label]="one.name | translate"
              [disabled]="ready() && !possible(one.code)" (click)="form.controls.kind.setValue(one.code)"
            >
              <i class="bi" [class]="one.icon" aria-hidden="true"></i>
              <span>{{ one.name | translate }}<small>{{ one.example | translate }}</small></span>
            </button>
          }
        </div>
        @if (ready() && (!measures().length || !events().length)) {
          <div class="form-text mt-n2 mb-3">
            @if (target()) {
              @if (!measures().length && !events().length) { {{ "Cet appareil n'a encore envoyé ni mesure ni événement." | translate }} }
              @else if (!measures().length) { {{ "Cet appareil n'envoie pas de mesure." | translate }} }
              @else { {{ "Cet appareil n'annonce aucun événement." | translate }} }
            } @else if (roomId()) {
              @if (!measures().length && !events().length) { {{ "Les appareils de cette pièce n'ont encore envoyé ni mesure ni événement." | translate }} }
              @else if (!measures().length) { {{ "Les appareils de cette pièce n'envoient pas de mesure." | translate }} }
              @else { {{ "Les appareils de cette pièce n'annoncent aucun événement." | translate }} }
            } @else {
              @if (!measures().length && !events().length) { {{ "Les appareils de ce lieu n'ont encore envoyé ni mesure ni événement." | translate }} }
              @else if (!measures().length) { {{ "Les appareils de ce lieu n'envoient pas de mesure." | translate }} }
              @else { {{ "Les appareils de ce lieu n'annoncent aucun événement." | translate }} }
            }
          </div>
        }

        @switch (kind()) {
          @case ('measure') {
            <label class="form-label" for="rule-measure">{{ 'Mesure' | translate }}</label>
            <select id="rule-measure" class="form-select mb-3" formControlName="measure">
              @for (signal of measures(); track signal.code) {
                <option [value]="signal.code">{{ signal.name }}</option>
              }
            </select>
            <div class="row g-3 mb-3">
              <div class="col-7">
                <label class="form-label" for="rule-comparison">{{ 'Quand elle passe' | translate }}</label>
                <select id="rule-comparison" class="form-select" formControlName="comparison">
                  <option value="above">{{ 'au-dessus de' | translate }}</option>
                  <option value="below">{{ 'au-dessous de' | translate }}</option>
                </select>
              </div>
              <div class="col-5">
                <label class="form-label" for="rule-threshold">{{ 'Seuil' | translate }}{{ unit() ? ' (' + unit() + ')' : '' }}</label>
                <input id="rule-threshold" type="number" step="any" class="form-control" formControlName="threshold" />
              </div>
            </div>
            @if (measured(); as device) {
              <kiwibi-recent-values [device]="device" [metric]="measure()" />
            }
            <div class="form-label" id="rule-when-title">{{ 'Quand prévenir ?' | translate }}</div>
            <div class="btn-group w-100" role="group" aria-labelledby="rule-when-title" aria-describedby="rule-when-help">
              <button type="button" class="btn btn-plain" [class.active]="lasting()" [attr.aria-pressed]="lasting()" (click)="wait(true)">{{ 'Seulement si ça dure' | translate }}</button>
              <button type="button" class="btn btn-plain" [class.active]="!lasting()" [attr.aria-pressed]="!lasting()" (click)="wait(false)">{{ 'Même un instant' | translate }}</button>
            </div>
            <div class="form-text" id="rule-when-help">
              @if (lasting()) { {{ 'Une porte de frigo ouverte un instant ne dérange personne.' | translate }} }
              @else { {{ 'Dès que ça dépasse, même si la mesure est déjà revenue à la normale.' | translate }} }
            </div>
            @if (lasting()) {
              <label class="form-label mt-3" for="rule-minutes">{{ 'Pendant plus de (minutes)' | translate }}</label>
              <input id="rule-minutes" type="number" min="1" max="1440" class="form-control" formControlName="minutes" />
            }
          }
          @case ('change') {
            <label class="form-label" for="rule-measure">{{ 'Mesure' | translate }}</label>
            <select id="rule-measure" class="form-select mb-3" formControlName="measure">
              @for (signal of measures(); track signal.code) {
                <option [value]="signal.code">{{ signal.name }}</option>
              }
            </select>
            <div class="btn-group w-100 mb-3" role="group" [attr.aria-label]="'Quand elle' | translate">
              @for (way of ways; track way.code) {
                <button
                  type="button" class="btn btn-plain" [class.active]="current().comparison === way.code" [attr.aria-pressed]="current().comparison === way.code"
                  (click)="form.controls.comparison.setValue(way.code)"
                ><i class="bi me-1" [class]="way.icon" aria-hidden="true"></i>{{ way.name | translate }}</button>
              }
            </div>
            <div class="row g-3 mb-3">
              <div class="col-6">
                <label class="form-label" for="rule-threshold">{{ 'De combien' | translate }}{{ unit() ? ' (' + unit() + ')' : '' }}</label>
                <input id="rule-threshold" type="number" step="any" min="0" class="form-control" formControlName="threshold" />
              </div>
              <div class="col-6">
                <label class="form-label" for="rule-span">{{ 'En combien de temps' | translate }}</label>
                <select id="rule-span" class="form-select" formControlName="minutes">
                  @for (span of spans(); track span) {
                    <option [ngValue]="span">{{ delayText(span) }}</option>
                  }
                </select>
              </div>
            </div>
            <kiwibi-recent-change
              [metric]="measure()" [comparison]="current().comparison!" [minutes]="current().minutes" [threshold]="current().threshold"
              [device]="current().deviceId" [place]="current().placeId" [room]="current().roomId ?? null"
            />
          }
          @case ('event') {
            <label class="form-label" for="rule-event">{{ 'Événement' | translate }}</label>
            <select id="rule-event" class="form-select" formControlName="event" aria-describedby="rule-event-help">
              @for (signal of events(); track signal.code) {
                <option [value]="signal.code">{{ signal.name }}</option>
              }
            </select>
            <div class="form-text" id="rule-event-help">{{ "Les répétitions dans le quart d'heure suivant ne préviennent pas de nouveau." | translate }}</div>
          }
          @case ('state') {
            <div class="row g-3 mb-3">
              <div class="col-7">
                <label class="form-label" for="rule-state">{{ 'État surveillé' | translate }}</label>
                <select id="rule-state" class="form-select" formControlName="signal">
                  @for (one of states(); track one.code) {
                    <option [value]="one.code">{{ one.name }}</option>
                  }
                </select>
              </div>
              <div class="col-5">
                <label class="form-label" for="rule-value">{{ 'Quand il vaut' | translate }}</label>
                <select id="rule-value" class="form-select" formControlName="state">
                  @for (value of values(); track value.code) {
                    <option [value]="value.code">{{ value.name }}</option>
                  }
                </select>
              </div>
            </div>
            @if (watched()) {
              <label class="form-label" for="rule-element">{{ 'Surveiller' | translate }}</label>
              <select id="rule-element" class="form-select mb-3" formControlName="element">
                <option value="">{{ 'Tous' | translate }}</option>
                @for (one of elements(); track one.id) {
                  <option [value]="one.id">{{ one.name }}</option>
                }
              </select>
            }
            <label class="form-label" for="rule-minutes">{{ 'Pendant plus de (minutes)' | translate }}</label>
            <input id="rule-minutes" type="number" min="0" max="1440" class="form-control" formControlName="minutes" aria-describedby="rule-minutes-help" />
            <div class="form-text" id="rule-minutes-help">{{ "Le décompte commence quand Kiwibi voit l'état changer. Si l'appareil est hors ligne, l'alerte attend son retour." | translate }}</div>
          }
          @case ('silence') {
            <kiwibi-silence-fields
              [device]="current().deviceId" [place]="current().placeId" [room]="current().roomId ?? null" [agreed]="agreed()"
              [minutes]="current().minutes" (minutesChange)="form.controls.minutes.setValue($event)" [(value)]="silence"
            />
          }
          @case ('battery') {
            <div class="form-label" id="rule-notice-title">{{ 'Me prévenir' | translate }}</div>
            <div class="btn-group w-100" role="group" aria-labelledby="rule-notice-title" aria-describedby="rule-notice-help">
              @for (one of notices(); track one) {
                <button
                  type="button" class="btn btn-plain" [class.active]="current().minutes === one" [attr.aria-pressed]="current().minutes === one"
                  (click)="form.controls.minutes.setValue(one)"
                >{{ '{{delay}} avant' | translate: { delay: delayText(one) } }}</button>
              }
            </div>
            <div class="form-text" id="rule-notice-help">
              {{ "Kiwibi se fie à la dernière décharge complète de chaque appareil. Tant qu'il n'en a pas vu une, jusqu'à 5 %, il ne peut pas prévenir." | translate }}
            </div>
          }
          @case ('online') {
            <label class="form-label" for="rule-minutes">{{ 'Après une absence de plus de (minutes)' | translate }}</label>
            <input id="rule-minutes" type="number" min="0" max="1440" class="form-control" formControlName="minutes" aria-describedby="rule-minutes-help" />
            <div class="form-text" id="rule-minutes-help">
              {{ "0 : à chaque arrivée en ligne. Une première connexion prévient toujours ; les retours dans le quart d'heure suivant ne préviennent pas de nouveau." | translate }}
            </div>
          }
          @default {
            <label class="form-label" for="rule-minutes">{{ 'Depuis plus de (minutes)' | translate }}</label>
            <input id="rule-minutes" type="number" min="1" max="1440" class="form-control" formControlName="minutes" />
          }
        }

        @if (mayFollow()) {
          <div class="form-label mt-3">{{ 'Seulement quand la maison est en' | translate }}</div>
          <kiwibi-mode-chips [label]="'Seulement quand la maison est en' | translate" [(chosen)]="onlyIn" />
          <div class="form-text">@if (onlyIn().length) { {{ 'Dans un autre mode, cette règle ne surveille pas.' | translate }} } @else { {{ 'Rien de choisi : elle surveille tout le temps.' | translate }} }</div>
        }
        <label class="form-check form-switch mt-3">
          <input type="checkbox" role="switch" class="form-check-input" formControlName="urgent" aria-describedby="rule-urgent-help" />
          <span class="form-check-label">{{ 'Alerte urgente' | translate }}</span>
        </label>
        <div class="form-text" id="rule-urgent-help">
          @if (current().urgent) {
            {{ "Prévient tout de suite, même pendant les heures calmes, sauf ceux qui l'ont refusé. Un téléphone en « Ne pas déranger » peut rester muet, et Kiwibi n'est pas une alarme de sécurité." | translate }}
          } @else {
            {{ 'Prévient même pendant les heures calmes. À garder pour ce qui ne peut pas attendre le matin.' | translate }}
          }
        </div>
        @if (clear(); as said) {
          <div class="kb-clear mt-3" role="status">
            <strong>{{ 'En clair' | translate }}</strong>
            <span class="d-block text-break kb-sentence">{{ said }}</span>
            <span class="d-block">{{ 'Kiwibi prévient les personnes qui ont accès au lieu « {{place}} ».' | translate: { place: placeName() } }}</span>
          </div>
        }
      </div>
    </kiwibi-dialog>
  `,
})
export class RuleDialog extends DialogBase implements OnInit {
  rule: AlertRule | null = null;
  /** Pour une nouvelle règle sur un seul appareil. */
  device: { id: string; name: string } | null = null;
  /** Une règle déjà remplie (un exemple, ou une proposition de l'assistant, qui donne alors « submit » : quoi faire à la place d'enregistrer). */
  draft: RuleDraft | null = null;
  submit: ((rule: RuleDraft) => Promise<unknown>) | null = null;
  /** Si l'on préfère n'en surveiller qu'un : ceux du lieu de « draft », ou tous, chacun avec son lieu. */
  devices: { id: string; name: string; placeId?: string }[] = [];
  /** Une fois la règle créée : ce qu'elle surveille, en une phrase. */
  text = '';

  private readonly http = inject(HttpClient);
  private readonly catalog = inject(Catalog);
  private readonly reports = latest(httpResource<DeviceReports>(() => '/api/devices/reports'));
  /** Le catalogue et ce que les appareils annoncent sont lus : avant, rien n'est jugé impossible. */
  protected readonly ready = computed(() => this.catalog.ready() && !!this.reports());
  protected readonly park = inject(Park);
  protected readonly rooms = inject(Rooms);
  protected readonly iconOfRoom = iconOfRoom;

  protected readonly delayText = delayText;
  protected readonly ways: { code: Comparison; name: string; icon: string }[] = [
    { code: 'above', name: mark('Monte'), icon: 'bi-arrow-up' },
    { code: 'below', name: mark('Baisse'), icon: 'bi-arrow-down' },
  ];
  /** Pour un appareil : ce que sa carte sait annoncer. Pour un lieu : tout ce que les cartes du compte ont décrit. */
  private readonly words = computed(() => {
    const device = this.target();
    return device ? this.catalog.of(device) : this.catalog.all();
  });
  /** Ce que l'appareil surveillé, ou les appareils du lieu, peuvent annoncer ; et ce que la règle surveille déjà. */
  protected readonly measures = computed(() => this.signals('measure'));
  protected readonly events = computed(() => this.signals('event'));
  protected readonly states = computed(() => this.words().lasting());
  /** Un état ne se propose que si une carte en décrit ; « aucun signe », jamais depuis l'assistant : l'accord de la personne se donne ici. */
  protected readonly kinds = computed(() => kinds.filter(({ code }) =>
    code === 'state' ? this.states().length || this.kind() === 'state' : code !== 'silence' || !this.submit));

  protected readonly form = inject(NonNullableFormBuilder).group({
    name: '', placeId: '', deviceId: '', kind: 'offline' as AlertKind, measure: '', event: '',
    comparison: 'above' as Comparison, threshold: null as number | null, minutes: usualWait, signal: '', state: '', element: '', urgent: false,
  });
  private readonly typed = toSignal(this.form.valueChanges.pipe(map(() => this.form.getRawValue())), { initialValue: this.form.getRawValue() });
  protected readonly kind = toSignal(this.form.controls.kind.valueChanges, { initialValue: 'offline' as AlertKind });
  protected readonly measure = toSignal(this.form.controls.measure.valueChanges, { initialValue: '' });
  private readonly signal = toSignal(this.form.controls.signal.valueChanges, { initialValue: '' });
  protected readonly values = computed(() => this.states().find((s) => s.code === this.signal())?.values ?? []);
  /** L'appareil d'une règle d'état : on peut n'y surveiller qu'une porte. */
  protected readonly watched = computed(() => (this.kind() === 'state' && (this.device?.id ?? this.rule?.deviceId)) || undefined);
  private readonly holder = httpResource<Device>(() => this.watched() && `/api/devices/${encodeURIComponent(this.watched()!)}`);
  protected readonly elements = computed(() => {
    const [kind, id] = [this.signal().split('.')[0], this.watched()];
    const name = (id && this.catalog.contractOf(id)?.kinds?.find((k) => k.kind === kind)?.name) || '';
    return (this.holder.hasValue() ? this.holder.value().elements : []).filter((e) => e.kind === kind).map((e) => ({ id: e.id, name: label(e, name) }));
  });
  protected readonly placeId = toSignal(this.form.controls.placeId.valueChanges, { initialValue: '' });
  private readonly one = toSignal(this.form.controls.deviceId.valueChanges, { initialValue: '' });
  protected readonly here = computed(() => this.devices.filter((d) => (d.placeId ?? this.draft?.placeId) === this.placeId()));
  protected readonly narrow = computed(() => this.here().length > 1);
  protected readonly asked = signal<Aim>('place');
  /** « Une pièce » s'il y en a dans ce lieu, « Un appareil » s'il y en a plusieurs à choisir. */
  protected readonly aims = computed(() =>
    aims.filter(({ code }) => code === 'place' || (code === 'room' ? this.rooms.in(this.placeId()).length > 0 : this.narrow())));
  protected readonly aim = computed(() => (this.aims().some((one) => one.code === this.asked()) ? this.asked() : 'place'));
  /** La pièce choisie ; dans un autre lieu, ou si elle a été supprimée, plus aucune. */
  protected readonly room = linkedSignal<string[], string | null>({
    source: () => this.rooms.in(this.placeId()).map((one) => one.id),
    computation: (known, before) => (before?.value && known.includes(before.value) ? before.value : null),
  });
  protected readonly roomId = computed(() => (this.fixed || this.aim() !== 'room' ? null : this.room()));
  /** L'appareil surveillé ; null : tout le lieu, ou toute la pièce. */
  protected readonly target = computed(() => this.device?.id ?? this.rule?.deviceId ?? ((this.aim() === 'device' && this.one()) || null));
  /** Celui dont on montre les valeurs récentes : le seul du lieu, à défaut d'en avoir choisi un. */
  protected readonly measured = computed(() => {
    const senders = Object.entries(this.reports() ?? {}).filter(([, one]) => one.placeId === this.placeId() && (!this.roomId() || one.roomId === this.roomId()) && one.signals.includes(this.measure()));
    return this.target() ?? (senders.length === 1 ? senders[0][0] : null);
  });
  private readonly modes = inject(Modes);
  protected readonly onlyIn = signal<HouseMode[]>([]);
  /** « Aucun signe » suit déjà le mode de lui-même : il attend quand la maison est vide. */
  protected readonly mayFollow = computed(() => this.kind() !== 'silence' && this.modes.uses(this.watchedPlace()));
  /** Pour « aucun signe » : les heures, les détecteurs et l'accord. */
  protected readonly silence = signal<SilenceDraft>(firstSilence());
  private readonly fields = viewChild(SilenceFields);
  /** L'accord noté vaut pour l'endroit d'origine : ailleurs vit peut-être quelqu'un d'autre. */
  protected readonly agreed = computed(() => {
    const now = this.current();
    return this.rule && now.placeId === this.rule.placeId && now.deviceId === this.rule.deviceId && (now.roomId ?? null) === (this.rule.roomId ?? null)
      ? this.rule.silence ?? null : null;
  });
  protected readonly unit = computed(() => this.words().signal(this.measure())?.unit ?? null);

  /** Un champ vidé pour taper un autre nombre ne veut pas dire « même un instant ». */
  protected readonly lasting = computed(() => this.typed().minutes !== 0);

  protected wait(lasting: boolean): void {
    if (lasting !== this.lasting()) this.form.controls.minutes.setValue(lasting ? usualWait : 0);
  }

  private signals(kind: 'measure' | 'event'): Signal[] {
    const reported = this.catalog.reported(this.reports(), kind, this.target(), this.placeId(), this.roomId());
    const same = this.rule && (this.rule.kind === kind || (kind === 'measure' && this.rule.kind === 'change'));
    const kept = same && this.rule?.signal && !reported.some((s) => s.code === this.rule!.signal)
      ? this.words().signal(this.rule.signal) : undefined;
    return kept ? [...reported, kept] : reported;
  }

  protected possible(kind: AlertKind): boolean {
    if (kind === 'battery') return this.measures().some((s) => s.code === 'battery');
    return kind === 'measure' || kind === 'change' ? this.measures().length > 0 : kind === 'event' ? this.events().length > 0 : true;
  }

  /** Le nom de l'appareil, si la règle ne vaut que pour lui. */
  protected get fixed(): string | null {
    return this.device?.name ?? (this.rule?.deviceId ? this.rule.target : null);
  }

  constructor() {
    super();
    // Sans choix, ou si le choix n'a pas de sens pour ce qui est surveillé, c'est le premier de la liste. Le catalogue
    // peut arriver après l'ouverture de la fenêtre.
    effect(() => {
      const [measures, events] = [this.measures(), this.events()];
      if (!this.ready()) return;
      untracked(() => {
        const { controls } = this.form;
        const fit = (control: typeof controls.measure, list: Signal[]) => {
          if (!list.some((s) => s.code === control.value)) control.setValue(list[0]?.code ?? '');
        };
        fit(controls.measure, measures);
        fit(controls.event, events);
        if (!this.possible(controls.kind.value)) controls.kind.setValue('offline');
      });
    });
    effect(() => {
      const [signal, values] = [this.states()[0]?.code, this.values()];
      untracked(() => {
        const { controls } = this.form;
        if (signal && !controls.signal.value) controls.signal.setValue(signal);
        // Un autre état a d'autres valeurs.
        if (values.length && !values.some((v) => v.code === controls.state.value)) controls.state.setValue(values[0].code);
      });
    });
    // « Un appareil » : le premier du lieu, jusqu'à ce qu'on en choisisse un autre.
    effect(() => {
      const [aim, here] = [this.aim(), this.here()];
      if (aim === 'device') untracked(() => this.one() || this.form.controls.deviceId.setValue(here[0].id));
    });
    // La liste des portes arrive après la fenêtre : le choix de la règle ne s'affiche qu'une fois sa ligne présente.
    effect(() => {
      if (this.elements().length) untracked(() => setTimeout(() => this.form.controls.element.setValue(this.form.controls.element.value)));
    });
  }

  ngOnInit(): void {
    const rule = this.rule ?? this.draft;
    this.form.patchValue({
      name: rule?.name ?? '',
      placeId: rule?.placeId ?? this.park.places()?.[0]?.id ?? '',
      kind: rule?.kind ?? 'offline',
      measure: (rule?.kind === 'measure' || rule?.kind === 'change' ? rule.signal : null) ?? '',
      event: (rule?.kind === 'event' ? rule.signal : null) ?? '',
      comparison: rule?.comparison ?? 'above',
      threshold: rule?.threshold ?? null,
      minutes: rule?.minutes ?? usualWait,
      signal: (rule?.kind === 'state' ? rule.signal : null) ?? '',
      state: rule?.state ?? '',
      element: rule?.element ?? '',
      urgent: rule?.urgent ?? false,
    });
    this.onlyIn.set(rule?.modes ?? []);
    if (rule?.silence) this.silence.set({ ...rule.silence });
    if (rule?.roomId) {
      this.asked.set('room');
      this.room.set(rule.roomId);
    }
    // Une panne, un état ou un dépassement se juge après un délai : une pointe d'un instant est rarement un problème.
    // Un appareil d'un autre lieu n'est plus dans la liste.
    this.form.controls.placeId.valueChanges.subscribe(() => this.form.controls.deviceId.setValue(''));
    this.form.controls.kind.valueChanges.subscribe((kind) => this.form.controls.minutes.setValue(kind === 'offline' || kind === 'state' || kind === 'measure' ? usualWait : kind === 'change' ? 60 : kind === 'silence' ? firstSilenceMinutes : kind === 'battery' ? batteryNotice : 0));
  }

  /** La règle, telle que la fenêtre la décrit en ce moment. */
  protected readonly current = computed((): RuleDraft => {
    const { name, placeId, kind, measure, event, comparison, threshold, minutes, signal, state, element, urgent } = this.typed();
    const [deviceId, measured] = [this.target(), kind === 'measure' || kind === 'change'];
    return {
      name: name.trim(), kind, placeId: deviceId ? null : placeId, roomId: this.roomId(), deviceId,
      signal: measured ? measure : kind === 'event' ? event : kind === 'state' ? signal : kind === 'battery' ? 'battery' : null,
      state: kind === 'state' ? state : null,
      element: (kind === 'state' && deviceId && element) || null,
      comparison: measured ? comparison : null,
      threshold: measured ? threshold : null,
      minutes: kind === 'event' ? 0 : (minutes ?? 0), urgent, silence: kind === 'silence' ? this.silence() : null,
      // Tant que les modes ne sont pas lus, ce que la règle avait est gardé.
      modes: kind === 'silence' || (this.ready() && this.modes.all() && !this.mayFollow()) ? [] : this.onlyIn(),
    };
  });
  /** « Maison : Température au-dessus de 5 °C ». Null tant qu'il manque de quoi la dire. */
  protected readonly clear = computed(() => {
    const draft = this.current();
    if (!this.ready() || ((draft.kind === 'measure' || draft.kind === 'change') && typeof draft.threshold !== 'number') || (!['offline', 'online', 'silence'].includes(draft.kind) && !draft.signal)) return null;
    return t('{{target}} : {{what}}', { target: this.holderName(), what: this.said() });
  });
  private readonly watchedPlace = computed(() => {
    const device = this.target();
    return (device ? this.reports()?.[device]?.placeId ?? this.devices.find((d) => d.id === device)?.placeId : null) ?? this.placeId();
  });
  protected readonly placeName = computed(() => this.park.placeName(this.watchedPlace()));
  /** Une règle créée avec une autre durée la garde dans la liste. */
  protected readonly spans = computed(() => [...new Set([...changeSpans, this.current().kind === 'change' ? this.current().minutes : 60])].sort((a, b) => a - b));

  /** Les délais proposés, et celui que la règle a déjà. */
  protected readonly notices = computed(() => [...new Set([...batteryNotices, this.current().kind === 'battery' ? this.current().minutes : batteryNotice])].sort((a, b) => a - b));

  private holderName(): string {
    const { deviceId, roomId } = this.current();
    const placeId = this.placeId();
    return this.fixed ?? this.devices.find((d) => d.id === deviceId)?.name ?? ((roomId && this.rooms.nameOf({ placeId, roomId })) || this.park.placeName(placeId));
  }

  private said(): string {
    const draft = this.current();
    return ruleText({ ...draft, elementName: this.elements().find((e) => e.id === draft.element)?.name ?? null }, this.words());
  }

  protected save(): Promise<void> {
    return this.run(async () => {
      if (!this.fixed && this.aim() === 'room' && !this.roomId()) throw new PageError(t('Choisissez une pièce.'));
      await this.fields()?.settled();
      const body = { ...this.current() };
      // Les détecteurs tels qu'ils sont montrés, même si personne n'y a touché.
      if (body.kind === 'silence') body.silence = this.fields()!.draft();
      // Sans nom, la règle prend celui de ce qu'elle surveille. « Aucun signe » se dit trop long pour un titre de message.
      body.name ||= body.kind === 'silence' ? t('Aucun signe') : this.said().slice(0, 60);
      this.text = t('{{target}} : {{what}}', { target: this.holderName(), what: this.said() });
      if (this.submit) return this.submit(body);
      return firstValueFrom<unknown>(this.rule
        ? this.http.put(`/api/alert-rules/${this.rule.id}`, { ...body, enabled: this.rule.enabled })
        : this.http.post('/api/alert-rules', { ...body, enabled: true }));
    });
  }
}
