import { Component, computed, inject } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { Favorites } from '../../core/favorites';
import { Park } from '../../core/park';
import { QuickOrders } from '../../core/quick-orders';
import { refreshOnChange } from '../../core/refresh';
import { Session } from '../../core/session';
import { Band } from '../../shared/band';
import { PauseBand } from '../../shared/pause-band';
import { AbsenceCard } from './absence-card';
import { ArrangeInvite } from './arrange-invite';
import { FirstStepsCard } from './first-steps';
import { HomeBoard } from './home-board';
import { HomeEditor } from './home-editor';
import { HomeGrid } from './home-grid';
import { QuestionList } from './question-list';
import { UnusualCard } from './unusual-card';
import { WatchCard } from './watch-card';

/** L'accueil : ce qui demande de l'attention, toujours en haut, puis les widgets que chacun choisit. */
@Component({
  imports: [AbsenceCard, ArrangeInvite, Band, FirstStepsCard, HomeEditor, HomeGrid, PauseBand, QuestionList, TranslatePipe, UnusualCard, WatchCard],
  providers: [HomeBoard, QuickOrders],
  templateUrl: './dashboard.html',
})
export class Dashboard {
  private readonly favorites = inject(Favorites);
  protected readonly board = inject(HomeBoard);
  protected readonly park = inject(Park);
  protected readonly session = inject(Session);

  protected readonly home = this.board.home;
  protected readonly failed = computed(() => this.park.failed() || this.board.failed());
  protected readonly firstSteps = computed(() => this.home()?.firstSteps ?? null);

  constructor() {
    refreshOnChange(this.board.reload);
    refreshOnChange(this.board.reloadEvents);
    refreshOnChange(() => this.favorites.list.reload(), 1000);
  }

  protected reload(): void {
    this.park.reload();
    this.board.reload();
  }
}
