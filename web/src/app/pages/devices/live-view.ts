import { HttpClient, httpResource } from '@angular/common/http';
import { Component, ElementRef, computed, inject, input, output, signal, viewChild } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { Order, Values } from '../../core/catalog';
import { Clock } from '../../core/clock';
import { ago } from '../../core/format';
import { latest } from '../../core/latest';
import { LivePlayer, LiveState } from '../../core/live-video';
import { Device, Page, Photo } from '../../core/models';
import { Session } from '../../core/session';
import { t } from '../../core/translation';
import { Dialogs } from '../../shared/dialogs';
import { PasswordDialog } from '../../shared/password-dialog';
import { PhotoImage } from './photo-image';

/** Safari sur iPhone n'agrandit que la vidéo elle-même, par sa propre fonction. */
type AppleVideo = HTMLVideoElement & { webkitEnterFullscreen?: () => void };

/** Le direct d'une caméra. Rien ne part de chez la personne tant que « Voir le direct » n'est pas touché. */
@Component({
  selector: 'kiwibi-live',
  imports: [PhotoImage, TranslatePipe],
  providers: [LivePlayer],
  template: `
    <section class="card" [attr.aria-label]="'Direct' | translate">
      @if (!state().on) {
        <div class="card-body kb-live-off">
          <i class="bi bi-camera-video-off" aria-hidden="true"></i>
          <h2 class="h3 mb-0">{{ 'Le direct est éteint' | translate }}</h2>
          @if (session.canManage()) {
            <p>{{ 'Allumez-le pour voir cette caméra en direct depuis Kiwibi. Les photos fonctionnent sans lui.' | translate }}</p>
            <button type="button" class="btn btn-primary" (click)="turnOn()"><i class="bi bi-camera-video me-2" aria-hidden="true"></i>{{ 'Allumer le direct' | translate }}</button>
          } @else {
            <p>{{ "Un administrateur de ce lieu peut l'allumer." | translate }}</p>
          }
        </div>
      } @else {
        <div class="kb-live" [class.veiled]="player.phase() !== 'live'">
          @if (player.stream(); as stream) {
            <video #video autoplay muted playsinline [srcObject]="stream" [muted]="true" [attr.aria-label]="'Vidéo de la caméra' | translate"></video>
          } @else if (background(); as last) {
            <kiwibi-photo [photo]="last.id" [description]="''" />
          }
          @switch (player.phase()) {
            @case ('ready') {
              <div class="kb-live-words">
                @if (player.problem(); as text) {
                  <p role="status">{{ text }}</p>
                }
                <button type="button" class="btn btn-primary" [disabled]="!device().online" (click)="watch()"><i class="bi bi-play-fill me-2" aria-hidden="true"></i>{{ 'Voir le direct' | translate }}</button>
                @if (!device().online) {
                  <p>{{ 'La caméra est hors ligne.' | translate }}</p>
                }
              </div>
              @if (background(); as last) {
                <span class="kb-live-chip end">{{ photoAge(last) }}</span>
              }
            }
            @case ('wait') {
              <div class="kb-live-words" role="status">
                <span class="spinner-border" aria-hidden="true"></span>
                <strong>{{ 'Connexion à la caméra…' | translate }}</strong>
                <span>{{ 'Quelques secondes' | translate }}</span>
              </div>
            }
            @case ('live') {
              <span class="kb-live-chip"><span class="kb-live-dot" aria-hidden="true"></span>{{ 'En direct' | translate }}</span>
              <span class="kb-live-chip end"><i class="bi bi-eye" aria-hidden="true"></i>{{ watchers() }}</span>
            }
            @case ('still') {
              <div class="kb-live-words" role="alert">
                <i class="bi bi-hourglass-split" aria-hidden="true"></i>
                <strong>{{ 'Vous regardez toujours ?' | translate }}</strong>
                <span>{{ "Le direct s'arrête dans 30 secondes." | translate }}</span>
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
        <div class="card-body kb-live-tools">
          @switch (player.phase()) {
            @case ('ready') {
              <p class="small text-secondary mb-0">
                <i class="bi bi-shield-check" aria-hidden="true"></i> {{ "Rien n'est enregistré. Chaque ouverture est notée dans le journal." | translate }}
              </p>
              @if (session.canManage()) {
                <button type="button" class="btn btn-plain" (click)="turnOff()">{{ 'Éteindre le direct' | translate }}</button>
              }
            }
            @case ('wait') {
              <button type="button" class="btn btn-plain" (click)="player.stop()">{{ 'Annuler' | translate }}</button>
            }
            @case ('live') {
              <div class="btn-group" role="group" [attr.aria-label]="'Qualité' | translate">
                <button type="button" class="btn btn-plain" [class.active]="!full()" [attr.aria-pressed]="!full()" (click)="choose(false)">{{ 'Fluide' | translate }}</button>
                <button type="button" class="btn btn-plain" [class.active]="full()" [attr.aria-pressed]="full()" (click)="choose(true)">{{ 'Haute définition' | translate }}</button>
              </div>
              @if (photo(); as order) {
                <button type="button" class="btn btn-plain" (click)="send()(order, {})"><i class="bi bi-camera me-2" aria-hidden="true"></i>{{ 'Photo' | translate }}</button>
              }
              <button type="button" class="btn btn-plain" (click)="enlarge()"><i class="bi bi-arrows-fullscreen me-2" aria-hidden="true"></i>{{ 'Plein écran' | translate }}</button>
              <button type="button" class="btn btn-plain" (click)="player.stop()"><i class="bi bi-stop-fill me-2" aria-hidden="true"></i>{{ 'Arrêter' | translate }}</button>
              <p class="small text-secondary mb-0">
                {{ full() ? ('Haute définition : préférez le Wi-Fi.' | translate) : ('Sans le son.' | translate) }}
                @if (player.watching().length > 1) {
                  {{ 'En ce moment : {{names}}.' | translate: { names: player.watching().join(', ') } }}
                }
              </p>
            }
            @case ('still') {
              <button type="button" class="btn btn-primary" (click)="player.stay()">{{ 'Continuer' | translate }}</button>
              <button type="button" class="btn btn-plain" (click)="player.stop()">{{ 'Arrêter' | translate }}</button>
            }
            @case ('failed') {
              <button type="button" class="btn btn-primary" (click)="watch()"><i class="bi bi-arrow-clockwise me-2" aria-hidden="true"></i>{{ 'Réessayer' | translate }}</button>
              @if (photo(); as order) {
                <button type="button" class="btn btn-plain" (click)="send()(order, {})"><i class="bi bi-camera me-2" aria-hidden="true"></i>{{ 'Photo' | translate }}</button>
              }
            }
          }
        </div>
      }
    </section>
  `,
})
export class LiveView {
  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);
  private readonly clock = inject(Clock);
  protected readonly session = inject(Session);
  protected readonly player = inject(LivePlayer);

  readonly device = input.required<Device>();
  readonly state = input.required<LiveState>();
  /** L'ordre « Prendre une photo » ; null si la caméra ne l'a pas, ou si la personne ne commande pas. */
  readonly photo = input.required<Order | null>();
  readonly send = input.required<(order: Order, data: Values) => Promise<boolean>>();
  readonly changed = output();

  private readonly id = computed(() => this.device().id);
  private readonly url = computed(() => `/api/devices/${encodeURIComponent(this.id())}/live`);
  private readonly video = viewChild<ElementRef<AppleVideo>>('video');
  protected readonly full = signal(false);

  private readonly photos = httpResource<Page<Photo>>(() => (this.state().on ? `/api/devices/${encodeURIComponent(this.id())}/photos` : undefined));
  private readonly lastPhotos = latest(this.photos, this.id);
  /** La dernière photo, en fond tant que la vidéo n'est pas là. */
  protected readonly background = computed(() => this.lastPhotos()?.items[0] ?? null);
  protected readonly photoAge = (photo: Photo) => t('Photo {{ago}}', { ago: ago(photo.at, this.clock.now()) });
  protected readonly watchers = computed(() => {
    const count = this.player.watching().length;
    return count > 1 ? t('{{count}} personnes regardent', { count }) : t('Vous seul regardez');
  });

  protected watch(): void {
    void this.player.start(this.id(), this.full());
  }

  protected choose(full: boolean): void {
    if (full === this.full()) return;
    this.full.set(full);
    this.watch();
  }

  protected enlarge(): void {
    const video = this.video()?.nativeElement;
    if (video?.requestFullscreen) void video.requestFullscreen();
    else video?.webkitEnterFullscreen?.();
  }

  protected async turnOn(): Promise<void> {
    const readers = this.state().readers ?? [];
    const dialog = await this.dialogs.open(PasswordDialog, {
      heading: t('Allumer le direct'), label: t('Allumer'),
      text: t('« {{name}} » pourra être regardée en direct dans Kiwibi.', { name: this.device().name }),
      points: [
        t('Les personnes qui ont accès à ce lieu pourront la regarder : {{names}}.', { names: readers.join(', ') }),
        t("Rien n'est enregistré, et rien ne part tant que personne ne regarde."),
        t('Chaque ouverture est notée : qui, quand, combien de temps.'),
        t('Prévenez les personnes qui vivent ou travaillent dans ce lieu.'),
      ],
      action: (password) => firstValueFrom(this.http.put(this.url(), { on: true, password })),
    });
    if (dialog.done) this.changed.emit();
  }

  protected async turnOff(): Promise<void> {
    const heading = t('Éteindre le direct');
    await this.dialogs.confirm(heading, t('Plus personne ne pourra regarder « {{name}} » en direct. Les photos continuent.', { name: this.device().name }), heading,
      () => firstValueFrom(this.http.put(this.url(), { on: false })));
    this.changed.emit();
  }
}
