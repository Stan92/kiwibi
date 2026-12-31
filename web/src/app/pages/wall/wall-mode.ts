import { HttpClient } from '@angular/common/http';
import { Component, OnDestroy, computed, inject, input, output, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { errorMessage } from '../../core/errors';
import { HouseMode, houseModes, modeName } from '../../core/modes';
import { t } from '../../core/translation';
import { WallModeView } from '../../core/walls';
import { WallSaid } from './wall-button';

/** Le temps de se raviser : un écran se frôle en passant. */
const DELAY = 5;

/** Le mode de la maison : quatre boutons. Rien ne part avant cinq secondes, pendant lesquelles on peut annuler. */
@Component({
  selector: 'kiwibi-wall-mode',
  imports: [TranslatePipe],
  template: `
    @if (one(); as house) {
      <article class="kb-wall-tile kb-wall-mode" [attr.aria-label]="title(house.placeName)">
        <h3>{{ house.placeName }}</h3>
        <div class="kb-modes" role="group" [attr.aria-label]="title(house.placeName)">
          @for (mode of houseModes; track mode.code) {
            <button type="button" [class.on]="shown() === mode.code" [attr.aria-pressed]="house.mode === mode.code" [disabled]="busy()" (click)="press(mode.code)">
              <i class="bi" [class]="mode.icon" aria-hidden="true"></i>{{ mode.name | translate }}
            </button>
          }
        </div>
        @if (asked(); as mode) {
          <div class="kb-wall-undo">
            <span role="status">{{ soon(mode) }}</span>
            <span aria-hidden="true">{{ left() }}</span>
            <button type="button" class="btn btn-plain" (click)="cancel()">{{ 'Annuler' | translate }}</button>
          </div>
        }
      </article>
    } @else {
      <article class="kb-wall-tile"><p class="kb-wall-metric mb-0">{{ 'Ce lieu ne se sert plus des modes de la maison.' | translate }}</p></article>
    }
  `,
})
export class WallMode implements OnDestroy {
  private readonly http = inject(HttpClient);
  /** Null : le lieu ne se sert plus des modes. */
  readonly one = input.required<WallModeView | null>();
  readonly said = output<WallSaid>();

  protected readonly houseModes = houseModes;
  protected readonly busy = signal(false);
  /** Le mode touché, pas encore envoyé. */
  protected readonly asked = signal<HouseMode | null>(null);
  protected readonly left = signal(DELAY);
  protected readonly shown = computed(() => this.asked() ?? this.one()?.mode);
  private timer: ReturnType<typeof setInterval> | undefined;

  protected readonly title = (place: string) => t('Mode de la maison : {{place}}', { place });
  protected readonly soon = (mode: HouseMode) => t('« {{mode}} » dans un instant', { mode: modeName(mode) });

  ngOnDestroy(): void {
    clearInterval(this.timer);
  }

  protected press(mode: HouseMode): void {
    this.cancel();
    // Le mode en cours : rien à changer, et le toucher annule un autre choix.
    if (mode === this.one()?.mode) return;
    this.asked.set(mode);
    this.left.set(DELAY);
    this.timer = setInterval(() => {
      this.left.update((seconds) => seconds - 1);
      if (this.left() <= 0) void this.send(mode);
    }, 1000);
  }

  protected cancel(): void {
    clearInterval(this.timer);
    this.asked.set(null);
  }

  private async send(mode: HouseMode): Promise<void> {
    clearInterval(this.timer);
    const house = this.one();
    if (!house) return this.cancel();
    const what = `${house.placeName} : ${modeName(mode)}`;
    this.busy.set(true);
    try {
      const { missed } = await firstValueFrom(this.http.post<{ missed: string[] }>(`/api/wall/widgets/${house.index}/mode`, { placeId: house.placeId, mode }));
      this.said.emit(missed.length ? { text: t('{{what}}, sauf : {{names}}', { what, names: missed.join(', ') }), failed: true } : { text: what, failed: false });
    } catch (error) {
      this.said.emit({ text: t('{{order}} : {{reason}}', { order: what, reason: errorMessage(error) }), failed: true });
    } finally {
      this.busy.set(false);
      this.asked.set(null);
    }
  }
}
