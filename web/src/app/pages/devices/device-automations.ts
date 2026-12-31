import { httpResource } from '@angular/common/http';
import { Component, computed, effect, inject, input, output, signal, viewChild } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { Catalog } from '../../core/catalog';
import { latest } from '../../core/latest';
import { Rooms } from '../../core/rooms';
import { Device } from '../../core/models';
import { refreshOnChange, reloader } from '../../core/refresh';
import { Automations, namesOf, roleIn } from '../../core/scenarios';
import { Modes } from '../../core/modes';
import { Scenes } from '../../core/scenes';
import { Session } from '../../core/session';
import { PauseBand } from '../../shared/pause-band';
import { ScenarioList } from '../automations/scenario-list';
import { DeviceSchedules } from './device-schedules';

/** Tout ce que Kiwibi fait de lui-même avec un appareil : ses commandes programmées, et les scénarios où il est. */
@Component({
  selector: 'kiwibi-device-automations',
  imports: [DeviceSchedules, PauseBand, RouterLink, ScenarioList, TranslatePipe],
  template: `
    <kiwibi-pause-band [place]="device().placeId" />
    <kiwibi-device-schedules [device]="device()" [paused]="paused()" (total)="scheduled.set($event)" />
    <section class="card mt-3" [attr.aria-label]="'Scénarios' | translate">
      <div class="card-header kb-head flex-wrap">
        <h2 class="h3 mb-0">{{ 'Scénarios' | translate }}</h2>
        @if (session.member() && session.canManage()) {
          <a class="btn btn-primary" routerLink="/automations/new" [queryParams]="{ device: device().id }"><i class="bi bi-plus-lg me-1" aria-hidden="true"></i>{{ 'Nouveau scénario' | translate }}</a>
        }
      </div>
      @if (scenarios().length) {
        <kiwibi-scenario-list [scenarios]="scenarios()" [names]="names()" [paused]="placePaused" (changed)="reload()" />
      } @else if (resource.error()) {
        <p class="card-body pt-0 mb-0" role="alert">
          {{ "Les automatismes n'ont pas pu être lus." | translate }}
          <button type="button" class="btn btn-link p-0 align-baseline" (click)="reload()">{{ 'Réessayer' | translate }}</button>
        </p>
      } @else if (all()) {
        <p class="card-body pt-0 mb-0 text-secondary">{{ "Aucun scénario ne concerne cet appareil : il peut en déclencher un, ou y être commandé." | translate }}</p>
      }
    </section>
  `,
})
export class DeviceAutomations {
  readonly device = input.required<Device>();
  /** Combien il y en a : le nombre de l'onglet. */
  readonly total = output<number>();

  private readonly catalog = inject(Catalog);
  private readonly rooms = inject(Rooms);
  private readonly scenes = inject(Scenes);
  protected readonly modes = inject(Modes);
  protected readonly session = inject(Session);
  readonly planner = viewChild.required(DeviceSchedules);
  protected readonly scheduled = signal(0);
  private readonly pauses = viewChild.required(PauseBand);

  protected readonly resource = httpResource<Automations>(() => '/api/automations');
  protected readonly all = latest(this.resource);
  protected readonly reload = reloader(this.resource);
  protected readonly names = computed(() => namesOf(this.all(), (id) => this.catalog.of(id), this.session.profile()?.id ?? null, (target) => this.rooms.nameOf(target), this.scenes.nameOf, this.modes.nameOf));
  private readonly deviceId = computed(() => this.device().id);
  protected readonly scenarios = computed(() => (this.all()?.scenarios ?? []).filter((one) => roleIn(one, this.deviceId())));
  protected readonly paused = computed(() => this.pauses().places().has(this.device().placeId));
  /** Un scénario suit la pause du lieu de l'appareil qui le déclenche. */
  protected readonly placePaused = (id: string): boolean =>
    this.pauses().places().has(this.all()?.devices.find((d) => d.id === id)?.placeId ?? '');

  constructor() {
    refreshOnChange(this.reload);
    effect(() => this.total.emit(this.scheduled() + this.scenarios().length));
  }
}
