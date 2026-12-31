import { HttpClient, httpResource } from '@angular/common/http';
import { Injectable, computed, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Values } from './catalog';
import { DeviceElement } from './elements';
import { errorMessage } from './errors';
import { Toasts } from './toasts';
import { t } from './translation';

/** Un réglage, un bouton ou une ampoule gardé sur le tableau de bord, avec ce qu'il faut pour le commander. */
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

  /** Range les favoris dans l'ordre donné ; l'écran le montre tout de suite. Rend faux si le serveur a refusé. */
  async arrange(ids: string[]): Promise<boolean> {
    const place = new Map(ids.map((id, index) => [id, index]));
    try {
      await firstValueFrom(this.http.put('/api/favorites/order', { ids }));
      this.list.set([...this.all()].sort((a, b) => (place.get(a.id) ?? Infinity) - (place.get(b.id) ?? Infinity)));
      return true;
    } catch (error) {
      this.toasts.failure(errorMessage(error));
      return false;
    } finally {
      this.list.reload();
    }
  }

  /** Ajoute ou retire ; un message bref dit ce qui a été fait. */
  async toggle(device: string, type: string, element: string | null, name: string): Promise<void> {
    const known = this.keys().get(keyOf(device, type, element));
    try {
      if (known) await firstValueFrom(this.http.delete(`/api/favorites/${known}`));
      else await firstValueFrom(this.http.post('/api/favorites', { deviceId: device, type, element }));
      this.toasts.success(known ? t('« {{name}} » retiré des favoris', { name }) : t('« {{name}} » ajouté aux favoris', { name }));
    } catch (error) {
      this.toasts.failure(errorMessage(error));
    }
    this.list.reload();
  }
}

const keyOf = (device: string, type: string, element: string | null) => `${device}|${type}|${element ?? ''}`;
