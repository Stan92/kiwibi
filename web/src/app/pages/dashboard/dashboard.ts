import { httpResource } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { Catalog } from '../../core/catalog';
import { Clock } from '../../core/clock';
import { describe } from '../../core/events';
import { time } from '../../core/format';
import { Home } from '../../core/home';
import { latest } from '../../core/latest';
import { DeviceEvent, Page } from '../../core/models';
import { Park } from '../../core/park';
import { refreshOnChange, reloader } from '../../core/refresh';
import { Session } from '../../core/session';
import { t } from '../../core/translation';
import { SceneList } from '../scenes/scene-list';
import { Band } from '../../shared/band';
import { EventList } from '../../shared/event-list';
import { PauseBand } from '../../shared/pause-band';
import { AbsenceCard } from './absence-card';
import { FavoriteList } from './favorite-list';
import { FirstStepsCard } from './first-steps';
import { ModeList } from './mode-list';
import { QuestionList } from './question-list';
import { RoomCards } from './room-cards';
import { UnusualCard } from './unusual-card';
import { WatchCard } from './watch-card';

/** L'accueil : ce qui demande de l'attention, ses favoris, ses pièces, et ce qui s'est passé aujourd'hui. */
@Component({
  imports: [AbsenceCard, Band, EventList, FavoriteList, FirstStepsCard, ModeList, PauseBand, QuestionList, RoomCards, RouterLink, SceneList, TranslatePipe, UnusualCard, WatchCard],
  templateUrl: './dashboard.html',
})
export class Dashboard {
  private readonly catalog = inject(Catalog);
  private readonly clock = inject(Clock);
  protected readonly park = inject(Park);
  protected readonly session = inject(Session);

  private readonly homeResource = httpResource<Home>(() => '/api/dashboard');
  protected readonly home = latest(this.homeResource);
  /** Une relecture demandée pendant une autre est refaite ensuite : les premiers pas suivent chaque étape. */
  private readonly reloadHome = reloader(this.homeResource);
  /** Minuit, à l'heure de la personne : la page laissée ouverte change de jour toute seule. */
  private readonly today = computed(() => new Date(this.clock.now()).setHours(0, 0, 0, 0));
  private readonly eventsResource = httpResource<Page<DeviceEvent>>(() => ({
    url: '/api/events', params: { page: 1, size: 10, from: new Date(this.today()).toISOString() },
  }));
  protected readonly events = latest(this.eventsResource);
  protected readonly failed = computed(() => this.park.failed() || !!this.homeResource.error() || !!this.eventsResource.error());
  protected readonly unfolded = signal(false);

  protected readonly firstSteps = computed(() => this.home()?.firstSteps ?? null);
  /** « Dernier : Porte d'entrée, Ouverte, 08:12 ». */
  protected readonly last = computed(() => {
    const [event] = this.events()?.items ?? [];
    return event
      ? t('Dernier : {{name}}, {{what}}, {{time}}', { name: event.deviceName, what: describe(event, this.catalog.of(event.deviceId)).text, time: time(event.at) })
      : t("Rien pour l'instant.");
  });

  constructor() {
    refreshOnChange(() => {
      this.reloadHome();
      this.eventsResource.reload();
    });
  }

  protected reload(): void {
    this.park.reload();
    this.reloadHome();
    this.eventsResource.reload();
  }
}
