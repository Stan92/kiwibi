import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, inject } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { Clock } from '../../core/clock';
import { ago } from '../../core/format';
import { Park } from '../../core/park';
import { Sensor, Sensors } from '../../core/sensors';
import { t } from '../../core/translation';
import { MenuAction, MoreMenu } from '../../shared/more-menu';
import { SensorActions } from './sensor-actions';

/** L'onglet « À qualifier » des appareils : les capteurs du commerce que Kiwibi ne sait pas encore lire. */
@Component({
  selector: 'kiwibi-sensors',
  imports: [MoreMenu, NgTemplateOutlet, TranslatePipe],
  template: `
    @if (ready().length) {
      <section class="card mb-4" [attr.aria-label]="'Messages à lire' | translate">
        <div class="card-header"><h2 class="h3 mb-0">{{ 'Messages à lire' | translate }}</h2></div>
        <ng-container [ngTemplateOutlet]="list" [ngTemplateOutletContext]="{ $implicit: ready() }" />
        <p class="card-body border-top small text-secondary mb-0">{{ 'Leurs messages sont gardés 7 jours.' | translate }}</p>
      </section>
    }
    @if (silent().length) {
      <section class="card mb-4" [attr.aria-label]="'Pas encore de message' | translate">
        <div class="card-header"><h2 class="h3 mb-0">{{ 'Pas encore de message' | translate }}</h2></div>
        <ng-container [ngTemplateOutlet]="list" [ngTemplateOutletContext]="{ $implicit: silent() }" />
      </section>
    }
    @if (sensors.open()) {
      <button type="button" class="btn btn-primary" (click)="actions.add()">
        <i class="bi bi-plus-lg me-1" aria-hidden="true"></i>{{ 'Ajouter un capteur' | translate }}
      </button>
    }
    <ng-template #list let-rows>
      <ul class="list-unstyled mb-0">
        @for (row of $any(rows); track row.sensor.id) {
          <li class="card-body border-top kb-openable">
            <div class="d-flex align-items-start gap-3">
              <i class="bi fs-4" [class]="row.icon" aria-hidden="true"></i>
              <div class="flex-grow-1 min-w-0">
                <button type="button" class="kb-open text-break" (click)="actions.read(row.sensor)">{{ row.sensor.name }}</button>
                @if (row.sensor.suspended) { <span class="badge text-bg-secondary ms-2">{{ row.sensor.source ? ('Ignoré' | translate) : ('Suspendu' | translate) }}</span> }
                <div class="small">{{ row.state }}</div>
                <div class="small text-secondary">{{ row.where }}</div>
                @if (row.warning) { <div class="small text-danger">{{ row.warning }}</div> }
              </div>
              @if ((row.sensor.lastMessageAt || row.sensor.examples) && !(row.sensor.source && row.sensor.suspended)) {
                <button type="button" class="btn btn-primary btn-sm" [attr.aria-label]="row.qualify" (click)="actions.admit(row.sensor)">{{ 'Qualifier' | translate }}</button>
              }
              <kiwibi-more [label]="row.more" [actions]="row.menu" />
            </div>
          </li>
        }
      </ul>
    </ng-template>
  `,
})
export class SensorList {
  protected readonly sensors = inject(Sensors);
  protected readonly actions = inject(SensorActions);
  private readonly park = inject(Park);
  private readonly clock = inject(Clock);

  private readonly rows = computed(() => (this.sensors.all() ?? []).map((sensor) => this.rowOf(sensor)));
  protected readonly ready = computed(() => this.rows().filter((r) => r.sensor.lastMessageAt || r.sensor.examples));
  protected readonly silent = computed(() => this.rows().filter((r) => !r.sensor.lastMessageAt && !r.sensor.examples));

  private rowOf(sensor: Sensor) {
    const { name, messages } = sensor;
    const now = this.clock.now();
    const received = messages === 1 ? t('1 message reçu, {{ago}}', { ago: ago(sensor.lastMessageAt, now) })
      : t('{{count}} messages reçus, le dernier {{ago}}', { count: messages, ago: ago(sensor.lastMessageAt, now) });
    return {
      sensor,
      icon: messages ? 'bi-envelope-check' : sensor.examples ? 'bi-clipboard-check' : 'bi-hourglass-split text-secondary',
      state: messages ? received : sensor.examples ? t("Un exemple à lire ; rien reçu du capteur") : t('Attend son premier message'),
      where: [
        this.park.placeName(sensor.placeId),
        ...(sensor.source ? [t('par {{server}}', { server: sensor.source }), sensor.serial!] : []),
        ...(sensor.examples ? [sensor.examples === 1 ? t('1 exemple collé') : t('{{count}} exemples collés', { count: sensor.examples })] : []),
        t('ajouté {{ago}}', { ago: ago(sensor.createdAt, now) }),
      ].join(' · '),
      warning: sensor.unused ? t("Cet accès n'a jamais servi. S'il est inutile, supprimez-le.")
        : sensor.full ? t("Il envoie beaucoup : ses messages ne sont plus gardés jusqu'à demain.") : null,
      qualify: t('Qualifier {{name}}', { name }),
      more: t('Autres actions pour {{name}}', { name }),
      menu: this.menuOf(sensor),
    };
  }

  private menuOf(sensor: Sensor): MenuAction[] {
    const { name, suspended } = sensor;
    // Relayé par un serveur LoRaWAN : pas d'accès à lui, donc ni mot de passe ni exemple à coller.
    const own = !sensor.source;
    return [
      { icon: 'bi-envelope', name: t('Voir ses messages'), label: t('Voir les messages de {{name}}', { name }), run: () => this.actions.read(sensor) },
      ...(own ? [{ icon: 'bi-clipboard-plus', name: t('Coller un exemple'), label: t('Coller un exemple pour {{name}}', { name }), run: () => this.actions.paste(sensor) }] : []),
      { icon: 'bi-pencil', name: t('Modifier'), label: t('Modifier {{name}}', { name }), run: () => this.actions.edit(sensor) },
      ...(own ? [{ icon: 'bi-key', name: t('Changer le mot de passe'), label: t('Changer le mot de passe de {{name}}', { name }), run: () => this.actions.renew(sensor) }] : []),
      ...(own && this.sensors.web() ? [{ icon: 'bi-link-45deg', name: t('Adresse avec clé'), label: t('Adresse avec clé de {{name}}', { name }), run: () => this.actions.key(sensor) }] : []),
      own ? {
        icon: suspended ? 'bi-play-circle' : 'bi-pause-circle', name: suspended ? t("Rétablir l'accès") : t("Suspendre l'accès"),
        label: suspended ? t("Rétablir l'accès de {{name}}", { name }) : t("Suspendre l'accès de {{name}}", { name }), run: () => this.actions.suspend(sensor),
      } : {
        icon: suspended ? 'bi-play-circle' : 'bi-eye-slash', name: suspended ? t('Ne plus ignorer') : t('Ignorer ce capteur'),
        label: suspended ? t('Ne plus ignorer {{name}}', { name }) : t('Ignorer {{name}}', { name }), run: () => this.actions.suspend(sensor),
      },
      { icon: 'bi-trash', name: t('Supprimer'), label: t('Supprimer {{name}}', { name }), danger: true, run: () => this.actions.remove(sensor) },
    ];
  }
}
