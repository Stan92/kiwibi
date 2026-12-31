import { Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { Clock } from '@kiwibi/core/clock';
import { errorMessage } from '@kiwibi/core/errors';
import { dateTime } from '@kiwibi/core/format';
import { t } from '@kiwibi/core/translation';
import { LiveLink } from '@kiwibi/core/live-link';
import { Dialogs } from '@kiwibi/shared/dialogs';
import { Space } from '../core/space';
import { CardSheet } from './card-sheet';
import { MyCard } from './my-card';

/** Une heure avant la fin, le bandeau passe en couleur d'avertissement. */
const soon = 60 * 60 * 1000;

/** L'espace du visiteur : le temps qui lui reste, ses cartes, l'entrée dans Kiwibi, et l'effacement. */
@Component({
  imports: [TranslatePipe, CardSheet, MyCard],
  template: `
    @if (space.current(); as mine) {
      <div class="kb-alert kb-trial kb-sandbox-clock" [class.kb-soon]="ending()" role="status">
        <i class="bi bi-hourglass-split" aria-hidden="true"></i>
        <span>
          <strong>{{ 'Espace d\\'essai' | translate }}</strong> · {{ left() }}
        </span>
        <button type="button" class="btn btn-danger btn-sm ms-auto" (click)="erase()">
          <i class="bi bi-trash me-1" aria-hidden="true"></i>{{ 'Effacer mon espace maintenant' | translate }}
        </button>
      </div>

      <section class="card" aria-labelledby="kiwibi-title">
        <div class="card-header kb-head"><h1 class="h3 mb-0" id="kiwibi-title">{{ 'Votre espace d\\'essai' | translate }}</h1></div>
        <div class="card-body pt-0">
          <p>{{ "Dans Kiwibi, tout est réel : tableau de bord, mesures, commandes, alertes et automatismes. Une commande envoyée depuis Kiwibi arrive aussitôt à la carte virtuelle." | translate }}</p>
          @if (error(); as message) {
            <p class="text-danger" role="alert">{{ message }}</p>
          }
          <button type="button" class="btn btn-primary" [disabled]="opening()" (click)="openKiwibi()">
            <i class="bi bi-box-arrow-up-right me-2" aria-hidden="true"></i>{{ 'Ouvrir Kiwibi' | translate }}
          </button>
        </div>
      </section>

      <section class="kb-sheets" aria-labelledby="cards-title">
        <div>
          <h2 class="h3 mb-1" id="cards-title">{{ 'Vos cartes virtuelles' | translate }}</h2>
          <p class="text-secondary mb-0">{{ "Chaque fiche montre ce que la vraie carte afficherait. Touchez-la comme la vraie : faites arriver un événement, changez une mesure, débranchez-la ou faites-la planter, puis regardez ce que Kiwibi en dit." | translate }}</p>
        </div>
        <div class="kb-sheet-grid">
          @for (card of mine.cards; track card.profile) {
            <kiwibi-card-sheet [card]="card" />
          }
        </div>
      </section>

      <kiwibi-my-card [live]="live" />
    } @else if (space.current() === undefined) {
      <p class="text-secondary" role="status">{{ 'Chargement…' | translate }}</p>
    }
  `,
})
export class SpacePage implements OnInit {
  protected readonly space = inject(Space);
  private readonly router = inject(Router);
  private readonly dialogs = inject(Dialogs);
  private readonly clock = inject(Clock);

  protected readonly opening = signal(false);
  protected readonly error = signal<string | null>(null);

  private readonly end = computed(() => {
    const mine = this.space.current();
    return mine ? new Date(mine.expiresAt).getTime() : 0;
  });
  protected readonly ending = computed(() => this.end() - this.clock.now() < soon);
  protected readonly left = computed(() => {
    const minutes = Math.max(0, Math.floor((this.end() - this.clock.now()) / 60000));
    const date = dateTime(this.space.current()?.expiresAt ?? new Date().toISOString());
    return t('effacé dans {{hours}} h {{minutes}} min (le {{date}})', { hours: Math.floor(minutes / 60), minutes: minutes % 60, date });
  });

  /** Le bac à sable annonce chaque changement d'une carte (ordre reçu, mesures, liaison) : la page relit alors ses fiches. */
  protected readonly live = new LiveLink('/api/live', () => this.soon());
  private reading: Promise<void> | null = null;
  private again = false;

  constructor() {
    inject(DestroyRef).onDestroy(() => void this.live.close());
  }

  ngOnInit(): void {
    void this.refresh();
    void this.live.open();
  }

  /** Une seule lecture à la fois ; ce qui est annoncé pendant ce temps vaut une lecture de plus, pas une par annonce. */
  private soon(): void {
    if (this.reading) this.again = true;
    else this.reading = this.refresh().finally(() => {
      this.reading = null;
      if (this.again) {
        this.again = false;
        this.soon();
      }
    });
  }

  private async refresh(): Promise<void> {
    if (!(await this.space.load().catch(() => this.space.current()))) await this.router.navigateByUrl('/', { replaceUrl: true });
  }

  protected async openKiwibi(): Promise<void> {
    // Ouvert pendant le clic, sinon le navigateur bloquerait l'onglet ; l'adresse arrive juste après.
    const tab = window.open('', '_blank');
    this.opening.set(true);
    this.error.set(null);
    try {
      const url = await this.space.kiwibiUrl();
      if (tab) tab.location.href = url;
      else location.href = url;
    } catch (error) {
      tab?.close();
      this.error.set(errorMessage(error));
      await this.refresh();
    } finally {
      this.opening.set(false);
    }
  }

  protected async erase(): Promise<void> {
    const done = await this.dialogs.confirm(
      t('Effacer mon espace'),
      t("Votre espace d'essai est effacé tout de suite, avec ses cartes, ses mesures et tout ce que vous y avez fait. Rien ne pourra être récupéré."),
      t('Effacer maintenant'),
      () => this.space.erase(),
    );
    if (done) await this.router.navigateByUrl('/', { replaceUrl: true });
  }
}
