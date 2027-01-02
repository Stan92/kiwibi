import { NgTemplateOutlet } from '@angular/common';
import { httpResource } from '@angular/common/http';
import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { Clock } from '../../core/clock';
import { ago } from '../../core/format';
import { latest } from '../../core/latest';
import { Park } from '../../core/park';
import { refreshOnChange, reloader } from '../../core/refresh';
import { KnownSensor, Sensor, SensorGroup, Sensors, readingShort } from '../../core/sensors';
import { Session } from '../../core/session';
import { t } from '../../core/translation';
import { MenuAction, MoreMenu } from '../../shared/more-menu';
import { SensorActions } from './sensor-actions';

/** L'onglet « À qualifier » des appareils : les capteurs du commerce que Kiwibi ne sait pas encore lire. */
@Component({
  selector: 'kiwibi-sensors',
  imports: [MoreMenu, NgTemplateOutlet, TranslatePipe],
  template: `
    @for (group of groups(); track group.key) {
      <section class="card mb-4" [attr.aria-label]="group.title">
        <div class="card-body d-grid gap-3">
          <div class="d-flex align-items-start gap-3">
            <i class="bi bi-collection fs-4" aria-hidden="true"></i>
            <div class="min-w-0">
              <h2 class="h3 mb-0">{{ group.title }}</h2>
              @if (group.about) { <div class="small text-secondary">{{ group.about }}</div> }
            </div>
          </div>
          <p class="mb-0 text-break">{{ group.names }} {{ 'Ils envoient les mêmes valeurs : une seule fois suffit pour tous.' | translate }}</p>
          <div class="d-flex flex-wrap gap-2">
            <button type="button" class="btn btn-primary" (click)="actions.qualifyGroup(group.given)">{{ group.together }}</button>
            <button type="button" class="btn btn-plain" [attr.aria-expanded]="opened() === group.key" (click)="opened.set(opened() === group.key ? null : group.key)">
              {{ opened() === group.key ? ('Masquer la liste' | translate) : ('Voir la liste' | translate) }}
            </button>
          </div>
        </div>
        @if (opened() === group.key) { <ng-container [ngTemplateOutlet]="list" [ngTemplateOutletContext]="{ $implicit: group.rows }" /> }
      </section>
    }
    @if (alone().length) {
      <section class="card mb-4" [attr.aria-label]="'Messages à lire' | translate">
        <div class="card-header"><h2 class="h3 mb-0">{{ groups().length ? ('À qualifier un par un' | translate) : ('Messages à lire' | translate) }}</h2></div>
        <ng-container [ngTemplateOutlet]="list" [ngTemplateOutletContext]="{ $implicit: alone() }" />
        @if (relay(); as id) {
          <div class="card-body border-top">
            <button type="button" class="btn btn-plain btn-sm" (click)="actions.newcomers({ id })"><i class="bi bi-collection me-1" aria-hidden="true"></i>{{ 'Laisser entrer seuls les prochains…' | translate }}</button>
          </div>
        }
      </section>
    }
    @if (ready().length) { <p class="small text-secondary mb-4">{{ 'Leurs messages sont gardés 7 jours.' | translate }}</p> }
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
                @if (row.known; as known) { <div class="small">{{ known.like }}</div><div>{{ known.text }}</div> }
                <div class="small">{{ row.state }}</div>
                <div class="small text-secondary">{{ row.where }}</div>
                @if (row.warning) { <div class="small text-danger">{{ row.warning }}</div> }
              </div>
              @if (row.known; as known) {
                <button type="button" class="btn btn-primary btn-sm" [attr.aria-label]="known.accept" (click)="actions.accept(row.sensor)">{{ 'Accepter' | translate }}</button>
              } @else if ((row.sensor.lastMessageAt || row.sensor.examples) && !(row.sensor.source && row.sensor.suspended)) {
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

  private readonly session = inject(Session);
  private readonly resource = httpResource<{ groups: SensorGroup[]; known: KnownSensor[] }>(() => (this.sensors.all()?.length ? '/api/sensors/groups' : undefined));
  private readonly alike = latest(this.resource, this.session.profile);
  /** Le groupe dont la liste est ouverte. */
  protected readonly opened = signal<string | null>(null);

  private readonly rows = computed(() => {
    const known = new Map((this.alike()?.known ?? []).map((k) => [k.id, k]));
    return (this.sensors.all() ?? []).map((sensor) => this.rowOf(sensor, known.get(sensor.id)));
  });
  protected readonly ready = computed(() => this.rows().filter((r) => r.sensor.lastMessageAt || r.sensor.examples));
  protected readonly silent = computed(() => this.rows().filter((r) => !r.sensor.lastMessageAt && !r.sensor.examples));

  protected readonly groups = computed(() => {
    const rows = new Map(this.ready().map((r) => [r.sensor.id, r]));
    // Un capteur ignoré ou qualifié depuis n'y est plus.
    return (this.alike()?.groups ?? []).map((g) => ({ ...g, rows: g.ids.flatMap((id) => { const row = rows.get(id); return row && !row.sensor.suspended ? [row] : []; }) }))
      .filter((g) => g.rows.length > 1).map((g) => {
        const [count, names] = [g.rows.length, g.rows.slice(0, 4).map((r) => r.sensor.name).join(', ')];
        return {
          key: g.ids[0], rows: g.rows, given: { model: g.model, source: g.source, ids: g.rows.map((r) => r.sensor.id) } satisfies SensorGroup,
          title: t('{{count}} capteurs se ressemblent', { count }),
          about: [...(g.model ? [g.model] : []), ...(g.source ? [t('par {{server}}', { server: g.source })] : [])].join(' · '),
          names: count <= 4 ? `${names}.` : count === 5 ? t('{{names}} et 1 autre.', { names }) : t('{{names}} et {{count}} autres.', { names, count: count - 4 }),
          together: t('Qualifier les {{count}} ensemble', { count }),
        };
      });
  });
  protected readonly alone = computed(() => {
    const grouped = new Set(this.groups().flatMap((g) => g.rows.map((r) => r.sensor.id)));
    return this.ready().filter((r) => !grouped.has(r.sensor.id));
  });
  /** Le serveur à qui demander de laisser entrer les prochains. */
  protected readonly relay = computed(() => this.alone().find((r) => r.known?.relayId)?.known!.relayId ?? null);

  constructor() {
    const reload = reloader(this.resource);
    // Un capteur de plus ou de moins se montre aussitôt ; pour de simples messages, la lecture est lourde.
    const present = computed(() => (this.sensors.all() ?? []).map((s) => `${s.id}${s.suspended}${!!s.messages}`).join());
    let first = true;
    effect(() => {
      present();
      if (!first) untracked(reload);
      first = false;
    });
    refreshOnChange(reload, 15_000);
  }

  private rowOf(sensor: Sensor, known?: KnownSensor) {
    const { name, messages } = sensor;
    const now = this.clock.now();
    const received = messages === 1 ? t('1 message reçu, {{ago}}', { ago: ago(sensor.lastMessageAt, now) })
      : t('{{count}} messages reçus, le dernier {{ago}}', { count: messages, ago: ago(sensor.lastMessageAt, now) });
    return {
      sensor,
      known: known && !sensor.suspended ? { like: t('Le même modèle que « {{name}} »', { name: known.like }), text: readingShort(known.items), relayId: known.relayId, accept: t('Accepter {{name}}', { name }) } : null,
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
      menu: [...(known && !sensor.suspended ? [{ icon: 'bi-tags', name: t('Revoir ses réglages'), label: t('Revoir les réglages de {{name}}', { name }), run: () => this.actions.admit(sensor) }] : []), ...this.menuOf(sensor)],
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
