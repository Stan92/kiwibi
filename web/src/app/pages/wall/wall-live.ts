import { Component, DestroyRef, ElementRef, OnInit, afterNextRender, computed, effect, inject, input, output, signal, untracked, viewChild } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { LivePlayer } from '../../core/live-video';
import { t } from '../../core/translation';
import { privateImage } from '../../shared/private-image';

/** À l'approche de la fin, l'écran propose de continuer. */
export const LAST_CALL = 15;

/** « 1 min 05 s », « 40 s ». */
export const remaining = (seconds: number): string =>
  seconds < 60 ? `${seconds} s` : `${Math.floor(seconds / 60)} min ${String(seconds % 60).padStart(2, '0')} s`;

/**
 * Une caméra en direct sur l'écran mural, par-dessus tout le reste. Elle se referme seule : personne ne pense à
 * éteindre une tablette au mur.
 */
@Component({
  selector: 'kiwibi-wall-live',
  imports: [TranslatePipe],
  providers: [LivePlayer],
  host: { class: 'kb-wall-live', role: 'dialog', 'aria-modal': 'true', '[attr.aria-label]': 'title()', '(document:keydown.escape)': 'player.stop()' },
  template: `
    <div class="kb-wall-live-view" [class.veiled]="player.phase() !== 'live'">
      @if (player.stream(); as stream) {
        <video autoplay muted playsinline [srcObject]="stream" [muted]="true" [attr.aria-label]="'Vidéo de la caméra' | translate"></video>
      } @else if (background.source(); as source) {
        <img [src]="source" alt="" />
      }
      <span class="kb-live-chip kb-wall-live-name">
        @if (player.phase() === 'live') { <span class="kb-live-dot" aria-hidden="true"></span> }
        {{ title() }}
      </span>
      @switch (player.phase()) {
        @case ('wait') {
          <div class="kb-live-words" role="status">
            <span class="spinner-border" aria-hidden="true"></span>
            <strong>{{ 'Quelques secondes…' | translate }}</strong>
          </div>
        }
        @case ('failed') {
          <div class="kb-live-words" role="alert">
            <i class="bi bi-wifi-off" aria-hidden="true"></i>
            <strong>{{ "La vidéo n'arrive pas" | translate }}</strong>
            <span>{{ player.problem() }}</span>
          </div>
        }
      }
    </div>
    <div class="kb-wall-live-gauge" aria-hidden="true"><span [style.width.%]="gauge()"></span></div>
    <div class="kb-wall-live-bar">
      <span class="kb-wall-live-left">{{ words() }}</span>
      @if (player.phase() === 'failed') {
        <button type="button" class="btn btn-primary btn-lg" (click)="player.startWall(index())"><i class="bi bi-arrow-clockwise me-2" aria-hidden="true"></i>{{ 'Réessayer' | translate }}</button>
      } @else if (ending() && player.more()) {
        <button type="button" class="btn btn-primary btn-lg" (click)="player.extend()">{{ again() }}</button>
      }
      <button #close type="button" class="btn btn-plain btn-lg" (click)="player.stop()"><i class="bi bi-x-lg me-2" aria-hidden="true"></i>{{ 'Fermer' | translate }}</button>
    </div>
  `,
})
export class WallLive implements OnInit {
  protected readonly player = inject(LivePlayer);

  readonly index = input.required<number>();
  readonly name = input.required<string>();
  /** L'heure de la dernière photo, en fond le temps que la vidéo arrive. */
  readonly photoAt = input<string | null>(null);
  /** C'est fini : fermé, au bout du temps, ou arrêté par Kiwibi, qui dit alors pourquoi. */
  readonly closed = output<string | null>();

  private readonly closing = viewChild.required<ElementRef<HTMLButtonElement>>('close');
  protected readonly background = privateImage(() =>
    (this.photoAt() ? `/api/wall/widgets/${this.index()}/photo?v=${encodeURIComponent(this.photoAt()!)}` : undefined));

  private readonly now = signal(Date.now());
  protected readonly left = computed(() => {
    const ends = this.player.ends();
    return ends === null || this.player.phase() !== 'live' ? null : Math.max(0, Math.ceil((ends - this.now()) / 1000));
  });
  /** La durée d'une séance : la première que donne le serveur. */
  private readonly whole = signal(0);
  protected readonly gauge = computed(() => (this.whole() ? Math.min(100, ((this.left() ?? 0) / this.whole()) * 100) : 0));
  protected readonly ending = computed(() => (this.left() ?? Infinity) <= LAST_CALL);
  protected readonly title = computed(() =>
    this.player.phase() === 'live' ? t('{{name}}, en direct', { name: this.name() }) : this.name());
  protected readonly words = computed(() => {
    const left = this.left();
    if (left === null) return '';
    return this.ending() ? t('Le direct se ferme dans {{count}} s', { count: left }) : t('Encore {{time}}', { time: remaining(left) });
  });
  protected readonly again = computed(() => {
    const minutes = Math.round(this.whole() / 60);
    return minutes > 1 ? t('Encore {{count}} minutes', { count: minutes }) : t('Encore une minute');
  });

  constructor() {
    const ticking = setInterval(() => this.now.set(Date.now()), 500);
    inject(DestroyRef).onDestroy(() => clearInterval(ticking));
    afterNextRender(() => this.closing().nativeElement.focus());
    effect(() => {
      const ends = this.player.ends();
      if (ends !== null) untracked(() => this.whole.update((whole) => whole || Math.round((ends - Date.now()) / 1000)));
    });
    effect(() => {
      if (this.left() === 0) untracked(() => this.player.stop());
    });
    effect(() => {
      if (this.player.phase() === 'ready') untracked(() => this.closed.emit(this.player.problem()));
    });
  }

  ngOnInit(): void {
    void this.player.startWall(this.index());
  }
}
