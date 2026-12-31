import { TranslatePipe } from '@ngx-translate/core';
import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, computed, inject, input, model, signal } from '@angular/core';
import { LeafletDirective, LeafletLayersDirective } from '@bluehalo/ngx-leaflet';
import type * as L from 'leaflet';
import { firstValueFrom } from 'rxjs';
import { errorMessage } from '../core/errors';
import { MapBase, pin, toLatLng } from '../core/map';
import { Position } from '../core/models';
import { t } from '../core/translation';

interface Address {
  name: string;
  position: Position;
}

/** Six décimales : une dizaine de centimètres. */
const round = (latitude: number, longitude: number): Position => ({
  latitude: Number(latitude.toFixed(6)), longitude: Number(longitude.toFixed(6)),
});

/** Choisir une position : chercher une adresse, toucher la carte, ou prendre la sienne. */
@Component({
  selector: 'kiwibi-position',
  imports: [TranslatePipe, LeafletDirective, LeafletLayersDirective],
  template: `
    <div class="form-label" id="position-label">{{ 'Position (facultatif)' | translate }}</div>
    @if (base.settings(); as settings) {
      @if (settings.canSearch) {
        <div class="input-group mb-2">
          <input
            #text type="search" class="form-control" maxlength="200" [attr.aria-label]="'Adresse' | translate" [placeholder]="'Chercher une adresse' | translate"
            (keydown.enter)="$event.preventDefault(); search(text.value)"
          />
          <button type="button" class="btn btn-plain" [attr.aria-label]="'Chercher' | translate" [disabled]="busy()" (click)="search(text.value)">
            <i class="bi bi-search" aria-hidden="true"></i>
          </button>
        </div>
        @if (found(); as addresses) {
          <ul class="list-group mb-2" [attr.aria-label]="'Adresses trouvées' | translate">
            @for (address of addresses; track $index) {
              <li class="list-group-item p-0">
                <button type="button" class="btn btn-link text-start w-100" (click)="show(address.position)">{{ address.name }}</button>
              </li>
            } @empty {
              <li class="list-group-item text-secondary">{{ 'Aucune adresse trouvée.' | translate }}</li>
            }
          </ul>
        }
      }
      <div
        class="kb-map small" role="group" aria-labelledby="position-label" leaflet [leafletOptions]="options()!"
        [leafletLayers]="layers()" (leafletMapReady)="ready($event)" (leafletClick)="place($event.latlng)"
      ></div>
    } @else if (base.failed()) {
      <p class="text-secondary mb-0">{{ "Le fond de carte n'a pas pu être lu." | translate }}</p>
    }
    <div class="d-flex flex-wrap gap-2 mt-2">
      <button type="button" class="btn btn-plain" [disabled]="busy()" (click)="locate()">
        <i class="bi bi-crosshair me-2" aria-hidden="true"></i>{{ 'Ma position' | translate }}
      </button>
      @if (position()) {
        <button type="button" class="btn btn-plain" (click)="position.set(null)">{{ clearLabel() ?? ('Retirer la position' | translate) }}</button>
      }
    </div>
    <div class="small text-secondary mt-2" role="status">{{ problem() ?? help() }}</div>
  `,
})
export class PositionPicker {
  private readonly http = inject(HttpClient);
  private readonly destroyed = inject(DestroyRef);
  protected readonly base = inject(MapBase);

  readonly position = model<Position | null>(null);
  /** La position qui sert si aucune n'est choisie : celle du lieu, pour un appareil. */
  readonly fallback = input<Position | null>(null);
  /** Sans texte : « Retirer la position ». */
  readonly clearLabel = input<string>();

  private map: L.Map | null = null;
  // Calculées une fois : la carte garde ensuite sa vue, même si la position change.
  private built: L.MapOptions | null = null;
  protected readonly options = computed(() => {
    const start = this.position() ?? this.fallback();
    return (this.built ??= this.base.settings()
      ? this.base.options(start ? { center: toLatLng(start), zoom: 16 } : {})
      : null);
  });
  protected readonly layers = computed(() => {
    const own = this.position();
    const shown = own ?? this.fallback();
    if (!shown) return [];
    const marker = pin(shown, { category: 'other', icon: 'bi-cpu', color: 'other' }, own ? t('Position choisie') : t('Position du lieu'), false, {
      draggable: true, opacity: own ? 1 : 0.55,
    });
    marker.on('dragend', () => this.place(marker.getLatLng()));
    return [marker];
  });

  protected readonly help = computed(() => {
    if (this.position()) return t('Déplacez le point pour ajuster.');
    return this.fallback()
      ? t('Sans position propre, cet appareil est placé à celle de son lieu. Touchez la carte pour lui en donner une.')
      : t('Touchez la carte pour placer un point.');
  });
  protected readonly busy = signal(false);
  protected readonly found = signal<Address[] | null>(null);
  protected readonly problem = signal<string | null>(null);

  protected ready(map: L.Map): void {
    this.map = map;
    this.base.prepare(map, this.destroyed);
  }

  protected place(at: L.LatLng): void {
    const { lat, lng } = at.wrap();
    this.problem.set(null);
    this.position.set(round(lat, lng));
  }

  protected show(position: Position): void {
    this.found.set(null);
    this.problem.set(null);
    this.position.set(round(position.latitude, position.longitude));
    this.map?.setView(toLatLng(position), 17);
  }

  protected async search(text: string): Promise<void> {
    if (this.busy() || !text.trim()) return;
    this.busy.set(true);
    this.problem.set(null);
    this.found.set(null);
    try {
      this.found.set(await firstValueFrom(this.http.post<Address[]>('/api/map/search', { text })));
    } catch (error) {
      this.problem.set(errorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }

  /** Le navigateur demande l'accord, et refuse si la page n'est pas en HTTPS (sauf sur « localhost »). */
  protected locate(): void {
    const failed = () => {
      this.busy.set(false);
      this.problem.set(t('Votre position n\'est pas disponible. Vérifiez que le navigateur a le droit de la donner.'));
    };
    if (!navigator.geolocation) return failed();
    this.busy.set(true);
    navigator.geolocation.getCurrentPosition(
      ({ coords }) => {
        this.busy.set(false);
        this.show(coords);
      },
      failed,
      { enableHighAccuracy: true, timeout: 10_000 },
    );
  }
}
