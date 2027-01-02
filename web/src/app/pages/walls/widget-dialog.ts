import { httpResource } from '@angular/common/http';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TranslatePipe } from '@ngx-translate/core';
import { Catalog } from '../../core/catalog';
import { latest } from '../../core/latest';
import { LiveState } from '../../core/live-video';
import { Device } from '../../core/models';
import { Modes } from '../../core/modes';
import { Park } from '../../core/park';
import { Rooms } from '../../core/rooms';
import { Scenes } from '../../core/scenes';
import { mark, t } from '../../core/translation';
import {
  WallButtonChoice, WallWidget, WidgetKind, WidgetSize, defaultSize, needsDevice, needsMetric, isCommand, onceOnly, widgetSizes,
} from '../../core/walls';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';
import { sizeNames } from './widget-sizes';

/** Ce que chaque sorte de widget montre : son nom, son icône, une phrase. */
export const widgetKinds: { kind: WidgetKind; name: string; icon: string; text: string }[] = [
  { kind: 'clock', name: mark('Heure'), icon: 'bi-clock', text: mark("L'heure et la date, en grand.") },
  { kind: 'weather', name: mark('Météo'), icon: 'bi-cloud-sun', text: mark('Le temps du premier lieu placé sur la carte.') },
  { kind: 'troubles', name: mark('À voir'), icon: 'bi-exclamation-triangle', text: mark('Les alertes en cours et les appareils hors ligne.') },
  { kind: 'faults', name: mark('Matériel en défaut'), icon: 'bi-tools', text: mark('Seulement le matériel en panne, pour qui l\'entretient.') },
  { kind: 'place', name: mark('Lieu'), icon: 'bi-house', text: mark("Tous les appareils d'un lieu, ceux ajoutés plus tard compris.") },
  { kind: 'device', name: mark('Appareil'), icon: 'bi-cpu', text: mark('Un appareil et ses dernières mesures.') },
  { kind: 'value', name: mark('Grande valeur'), icon: 'bi-123', text: mark('Une seule mesure, lisible de loin.') },
  { kind: 'chart', name: mark('Courbe'), icon: 'bi-graph-up', text: mark('Une mesure sur les dernières 24 heures.') },
  { kind: 'photo', name: mark('Dernière photo'), icon: 'bi-camera', text: mark("La dernière photo d'une caméra.") },
  { kind: 'scene', name: mark('Ambiance'), icon: 'bi-stars', text: mark("Plusieurs lampes et appareils réglés d'un seul geste.") },
  { kind: 'mode', name: mark('Mode de la maison'), icon: 'bi-house-heart', text: mark('Présent, Absent, Nuit ou Vacances, à changer en passant.') },
  { kind: 'button', name: mark('Bouton'), icon: 'bi-toggle-on', text: mark('Une commande ou une ampoule, à toucher sur la tablette.') },
];

/** La clé d'un bouton proposé. */
const buttonKey = (b: { deviceId?: string | null; type?: string | null; element?: string | null }) =>
  `${b.deviceId ?? ''}|${b.type ?? ''}|${b.element ?? ''}`;

/**
 * Ajouter ou régler un widget : d'abord sa sorte, puis ce qu'il montre (un lieu, un appareil, une mesure, un bouton)
 * et sa taille. Rien ne part au serveur : l'écran entier est enregistré par sa page.
 */
@Component({
  imports: [DialogFrame, FormsModule, TranslatePipe],
  template: `
    <kiwibi-dialog
      [heading]="widget ? ('Régler un widget' | translate) : ('Ajouter un widget' | translate)" [label]="widget ? ('Valider' | translate) : ('Ajouter' | translate)"
      [error]="error()" (save)="save()" (cancel)="close()"
    >
      @if (!widget) {
        <fieldset class="mb-3">
          <legend class="form-label">{{ 'Ce que montre le widget' | translate }}</legend>
          <div class="kb-widget-kinds">
            @for (choice of kinds(); track choice.kind) {
              <label class="kb-widget-kind" [class.active]="kind() === choice.kind" [class.disabled]="choice.why">
                <input type="radio" class="visually-hidden" name="widget-kind" [value]="choice.kind" [disabled]="!!choice.why" [checked]="kind() === choice.kind" (change)="choose(choice.kind)" />
                <i class="bi" [class]="choice.icon" aria-hidden="true"></i>
                <strong>{{ choice.name }}</strong>
                <small>{{ choice.why ?? choice.text }}</small>
              </label>
            }
          </div>
        </fieldset>
      }

      @switch (kind()) {
        @case ('place') {
          <label class="form-label" for="widget-place">{{ 'Lieu' | translate }}</label>
          <select id="widget-place" class="form-select mb-3" [ngModel]="placeId()" (ngModelChange)="placeId.set($event)">
            <option [ngValue]="null" disabled>{{ 'Choisissez un lieu' | translate }}</option>
            @for (place of park.places() ?? []; track place.id) {
              <option [ngValue]="place.id">{{ place.name }}</option>
            }
          </select>
        }
        @case ('faults') {
          <label class="form-label" for="widget-faults">{{ 'Lieu' | translate }}</label>
          <select id="widget-faults" class="form-select mb-3" [ngModel]="placeId()" (ngModelChange)="placeId.set($event)">
            <option [ngValue]="null">{{ 'Tous les lieux de cet écran' | translate }}</option>
            @for (place of park.places() ?? []; track place.id) {
              <option [ngValue]="place.id">{{ place.name }}</option>
            }
          </select>
        }
        @case ('scene') {
          @if (scenes.all()?.length) {
            <label class="form-label" for="widget-scene">{{ 'Ambiance' | translate }}</label>
            <select id="widget-scene" class="form-select mb-1" [ngModel]="sceneId()" (ngModelChange)="sceneId.set($event)">
              <option [ngValue]="null" disabled>{{ 'Choisissez une ambiance' | translate }}</option>
              @for (scene of scenes.all(); track scene.id) {
                <option [ngValue]="scene.id">{{ park.placeName(scene.placeId) }} · {{ scene.name }}</option>
              }
            </select>
            <div class="form-text mb-3">{{ 'Toute personne devant cette tablette pourra la lancer.' | translate }}</div>
          } @else if (scenes.all()) {
            <p class="text-secondary small mb-3">{{ "Aucune ambiance pour le moment : créez-en une dans « Automatismes »." | translate }}</p>
          }
        }
        @case ('mode') {
          @if (modes.used().length) {
            <label class="form-label" for="widget-mode">{{ 'Lieu' | translate }}</label>
            <select id="widget-mode" class="form-select mb-1" [ngModel]="placeId()" (ngModelChange)="placeId.set($event)">
              <option [ngValue]="null" disabled>{{ 'Choisissez un lieu' | translate }}</option>
              @for (one of modes.used(); track one.placeId) {
                <option [ngValue]="one.placeId">{{ one.placeName }}</option>
              }
            </select>
            <div class="form-text mb-3">{{ 'Toute personne devant cette tablette verra si la maison est vide, et pourra changer de mode.' | translate }}</div>
          } @else if (modes.all()) {
            <p class="text-secondary small mb-3">{{ "Aucun lieu ne se sert des modes : allumez-les dans « Modes de la maison »." | translate }}</p>
          }
        }
        @case ('button') {
          <label class="form-label" for="widget-button">{{ 'Bouton' | translate }}</label>
          <select id="widget-button" class="form-select mb-1" [ngModel]="buttonChoice()" (ngModelChange)="buttonChoice.set($event)">
            <option [ngValue]="null" disabled>{{ 'Choisissez une commande' | translate }}</option>
            @for (choice of buttons(); track choice.key) {
              <option [ngValue]="choice.key">{{ choice.label }}</option>
            }
          </select>
          <div class="form-text mb-3">{{ "Seulement ce qui se commande d'un geste, sans avertissement." | translate }}</div>
        }
        @default {
          @if (kind(); as chosen) {
            @if (needsDevice(chosen)) {
              <label class="form-label" for="widget-device">{{ 'Appareil' | translate }}</label>
              <select id="widget-device" class="form-select mb-3" [ngModel]="deviceId()" (ngModelChange)="pickDevice($event)">
                <option [ngValue]="null" disabled>{{ 'Choisissez un appareil' | translate }}</option>
                @for (device of devices(); track device.id) {
                  <option [ngValue]="device.id">{{ device.label }}</option>
                }
              </select>
            }
            @if (chosen === 'photo' && camera(); as direct) {
              <div class="mb-3">
                <div class="form-check form-switch">
                  <input
                    class="form-check-input" type="checkbox" role="switch" id="widget-live" [disabled]="!direct.on && !live()"
                    [ngModel]="live()" (ngModelChange)="live.set($event)" aria-describedby="widget-live-hint"
                  />
                  <label class="form-check-label" for="widget-live">{{ 'Voir en direct en touchant la photo' | translate }}</label>
                </div>
                <div class="form-text" id="widget-live-hint">
                  @if (direct.on) {
                    {{ 'Quelques minutes à la fois. Toute personne devant cette tablette pourra regarder.' | translate }}
                  } @else {
                    {{ 'Le direct de cette caméra est éteint.' | translate }}
                    <a [href]="'/devices/' + deviceId() + '?tab=live'" target="_blank">{{ "L'allumer sur sa fiche" | translate }}</a>
                  }
                </div>
              </div>
            }
            @if (needsMetric(chosen) && deviceId()) {
              <label class="form-label" for="widget-metric">{{ 'Mesure' | translate }}</label>
              @if (metrics().length) {
                <select id="widget-metric" class="form-select mb-3" [ngModel]="metric()" (ngModelChange)="metric.set($event)">
                  @for (one of metrics(); track one.code) {
                    <option [ngValue]="one.code">{{ one.name }}</option>
                  }
                </select>
              } @else {
                <p class="text-secondary small mb-3">{{ "Cet appareil n'a encore envoyé aucune mesure." | translate }}</p>
              }
            }
          }
        }
      }

      @if (kind()) {
        <fieldset>
          <legend class="form-label">{{ 'Taille' | translate }}</legend>
          <div class="btn-group" role="group">
            @for (one of sizes; track one) {
              <input type="radio" class="btn-check" name="widget-size" [id]="'widget-size-' + one" [checked]="size() === one" (change)="size.set(one)" />
              <label class="btn btn-outline-primary" [for]="'widget-size-' + one">{{ sizeNames[one] | translate }}</label>
            }
          </div>
          <div class="form-text">{{ 'En portrait, un widget large prend toute la largeur.' | translate }}</div>
        </fieldset>
      }
    </kiwibi-dialog>
  `,
})
export class WidgetDialog extends DialogBase implements OnInit {
  /** Le widget à régler ; absent pour en ajouter un. */
  widget: WallWidget | null = null;
  /** Les sortes déjà sur l'écran : l'heure, la météo et « À voir » n'y vont qu'une fois. */
  present: WidgetKind[] = [];
  /** Faux : l'écran ne permet pas les boutons de commande. */
  commands = false;
  /** Rempli quand la fenêtre est validée. */
  result: WallWidget | null = null;

  protected readonly park = inject(Park);
  private readonly rooms = inject(Rooms);
  private readonly catalog = inject(Catalog);
  protected readonly scenes = inject(Scenes);
  protected readonly modes = inject(Modes);
  protected readonly sizes = widgetSizes;
  protected readonly sizeNames = sizeNames;
  protected readonly needsDevice = needsDevice;
  protected readonly needsMetric = needsMetric;

  private readonly all = latest(httpResource<Device[]>(() => '/api/map/devices'));
  private readonly offered = latest(httpResource<WallButtonChoice[]>(() => (this.kind() === 'button' ? '/api/walls/buttons' : undefined)));

  protected readonly kind = signal<WidgetKind | null>(null);
  protected readonly size = signal<WidgetSize>(1);
  protected readonly placeId = signal<string | null>(null);
  protected readonly deviceId = signal<string | null>(null);
  protected readonly metric = signal<string | null>(null);
  protected readonly live = signal(false);
  /** Le direct de la caméra choisie ; null si elle n'en a pas : rien n'est proposé. */
  protected readonly camera = latest(httpResource<LiveState>(() =>
    this.kind() === 'photo' && this.deviceId() ? `/api/devices/${encodeURIComponent(this.deviceId()!)}/live` : undefined), () => this.deviceId());
  protected readonly sceneId = signal<string | null>(null);
  protected readonly buttonChoice = signal<string | null>(null);

  protected readonly kinds = computed(() => widgetKinds.map((k) => ({
    ...k, name: t(k.name), text: t(k.text),
    why: onceOnly.includes(k.kind) && this.present.includes(k.kind) ? t("Déjà sur l'écran.")
      : isCommand(k) && !this.commands ? t('Permettez d\'abord les boutons de commande.') : null,
  })));

  /** Les appareils, lieu par lieu ; pour une photo, les caméras d'abord. */
  protected readonly devices = computed(() => {
    const camerasFirst = this.kind() === 'photo';
    return [...(this.all() ?? [])]
      .sort((a, b) => (camerasFirst ? Number(b.kind.category === 'camera') - Number(a.kind.category === 'camera') : 0)
        || this.park.placeName(a.placeId).localeCompare(this.park.placeName(b.placeId)) || a.name.localeCompare(b.name))
      .map((d) => ({ id: d.id, label: `${this.rooms.where(d)} · ${d.name}` }));
  });

  /** Les mesures déjà reçues de l'appareil choisi. */
  protected readonly metrics = computed(() => {
    const device = (this.all() ?? []).find((d) => d.id === this.deviceId());
    const words = this.catalog.of(device?.id);
    return (device?.latest ?? []).map((v) => ({ code: v.metric, name: words.name(v.metric) }));
  });

  protected readonly buttons = computed(() => (this.offered() ?? []).map((c) => ({
    key: buttonKey(c), choice: c, label: `${this.park.placeName(c.placeId)} · ${c.deviceName} · ${c.name}`,
  })));

  ngOnInit(): void {
    const widget = this.widget;
    if (!widget) return;
    this.kind.set(widget.kind);
    this.size.set(widget.size);
    this.placeId.set(widget.placeId ?? null);
    this.deviceId.set(widget.deviceId ?? null);
    this.metric.set(widget.metric ?? null);
    this.live.set(!!widget.live);
    this.sceneId.set(this.scenes.all()?.some((s) => s.id === widget.sceneId) ? widget.sceneId! : null);
    if (widget.kind === 'button') this.buttonChoice.set(buttonKey(widget));
  }

  protected choose(kind: WidgetKind): void {
    this.kind.set(kind);
    // Un seul lieu possible : il est choisi d'office.
    this.placeId.set(kind === 'mode' && this.modes.used().length === 1 ? this.modes.used()[0].placeId : null);
    this.size.set(defaultSize[kind]);
    this.error.set(null);
  }

  protected pickDevice(id: string): void {
    this.deviceId.set(id);
    this.metric.set(null);
    this.live.set(false);
    // La première mesure est choisie d'office : le plus souvent la seule.
    queueMicrotask(() => this.metric.set(this.metrics()[0]?.code ?? null));
  }

  protected save(): void {
    const kind = this.kind();
    if (!kind) return this.error.set(t('Choisissez ce que montre le widget.'));
    const size = this.size();
    let widget: WallWidget | null = { kind, size };
    if (kind === 'place' || kind === 'mode') widget = this.placeId() ? { kind, size, placeId: this.placeId() } : null;
    else if (kind === 'faults') widget = { kind, size, placeId: this.placeId() };
    else if (kind === 'scene') widget = this.sceneId() ? { kind, size, sceneId: this.sceneId() } : null;
    else if (kind === 'button') {
      const choice = this.buttons().find((b) => b.key === this.buttonChoice())?.choice;
      widget = choice ? { kind, size, deviceId: choice.deviceId, type: choice.type, element: choice.element } : null;
    } else if (needsDevice(kind)) {
      widget = !this.deviceId() || (needsMetric(kind) && !this.metric()) ? null
        : { kind, size, deviceId: this.deviceId(), metric: needsMetric(kind) ? this.metric() : null, live: kind === 'photo' && this.live() };
    }
    if (!widget) return this.error.set(t('Choisissez ce que montre le widget.'));
    this.result = widget;
    this.done = true;
    this.close();
  }
}
