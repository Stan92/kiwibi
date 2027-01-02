import { HttpClient, httpResource } from '@angular/common/http';
import { Injectable, computed, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Values } from './catalog';
import { DeviceElement } from './elements';
import { errorMessage } from './errors';
import { DeviceKind } from './models';
import { Toasts } from './toasts';
import { t } from './translation';

/** Un réglage, un bouton ou une ampoule gardé en favori, avec ce qu'il faut pour le commander. */
export interface Favorite {
  id: string;
  deviceId: string;
  deviceName: string;
  placeId: string;
  online: boolean;
  contractAt: string | null;
  state: Values;
  /** Le code de l'ordre ; pour une ampoule, sa sorte : « light ». */
  type: string;
  elementId: string | null;
  /** L'ampoule telle que la carte l'annonce ; null si elle a disparu. */
  element: DeviceElement | null;
  /** Ce qu'est l'appareil, pour son icône. */
  kind: DeviceKind;
}

/** Les favoris de la personne connectée : chacun a les siens. */
@Injectable({ providedIn: 'root' })
export class Favorites {
  private readonly http = inject(HttpClient);
  private readonly toasts = inject(Toasts);

  readonly list = httpResource<Favorite[]>(() => '/api/favorites');
  /** Les favoris lus ; aucun si la lecture a échoué (value() lèverait une erreur, et casserait l'écran). */
  readonly all = computed(() => (this.list.hasValue() ? this.list.value() : []));
  private readonly keys = computed(() => new Map(this.all().map((f) => [keyOf(f.deviceId, f.type, f.elementId), f.id])));

  has(device: string, type: string, element: string | null = null): boolean {
    return this.keys().has(keyOf(device, type, element));
  }

  /** Ajoute ou retire ; un message bref dit ce qui a été fait. */
  async toggle(device: string, type: string, element: string | null, name: string): Promise<void> {
    const known = this.keys().get(keyOf(device, type, element));
    try {
      if (known) {
        await firstValueFrom(this.http.delete(`/api/favorites/${known}`));
        this.toasts.success(t('« {{name}} » retiré des favoris', { name }));
      } else {
        const added = await firstValueFrom(this.http.post<{ id: string; onHome: boolean }>('/api/favorites', { deviceId: device, type, element }));
        const text = t('« {{name}} » ajouté aux favoris', { name });
        // Qui a choisi ses favoris un par un ne le verrait pas arriver sur son accueil.
        if (added.onHome) this.toasts.success(text);
        else this.toasts.offer(text, { label: t('Mettre sur mon accueil'), run: () => this.show(added.id, name) });
      }
    } catch (error) {
      this.toasts.failure(errorMessage(error));
    }
    this.list.reload();
  }

  private async show(id: string, name: string): Promise<void> {
    try {
      await firstValueFrom(this.http.post(`/api/me/home/favorites/${id}`, null));
      this.toasts.success(t('« {{name}} » est sur votre accueil', { name }));
    } catch (error) {
      this.toasts.failure(errorMessage(error));
    }
  }
}

const keyOf = (device: string, type: string, element: string | null) => `${device}|${type}|${element ?? ''}`;
