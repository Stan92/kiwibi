import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';

/** Où en est une carte : reliée à Kiwibi, en train de se relier, débranchée, ou en train de redémarrer. */
export type CardState = 'online' | 'connecting' | 'unplugged' | 'restarting';

export interface MeasureView {
  code: string;
  name: string;
  unit: string | null;
  decimals: number;
  value: number;
  min: number;
  max: number;
}

/** Un réglage reçu, déjà écrit comme la carte le montre (« 40 % », « Activé », le nom d'un choix). */
export interface SettingView {
  code: string;
  name: string;
  value: string;
}

/** Une ampoule derrière la passerelle ; son état se lit comme dans Kiwibi (`core/elements.ts`). */
export interface LampView {
  name: string;
  reachable: boolean;
  state: Record<string, string>;
}

export interface EventChoice {
  type: string;
  name: string;
}

export interface OrderView {
  at: string;
  name: string;
  detail: string | null;
  ok: boolean;
}

/** La fiche matérielle d'une carte virtuelle : ce que la vraie carte montrerait, et ce qu'on peut y toucher. */
export interface CardView {
  profile: string;
  name: string;
  state: CardState;
  version: string;
  measures: MeasureView[];
  settings: SettingView[];
  lamps: LampView[];
  events: EventChoice[];
  orders: OrderView[];
}

/** Ce qu'on fait à une carte « comme si on la touchait ». */
export type Touch = 'unplug' | 'plug' | 'restart' | 'crash';

export interface SpaceView {
  /** Quand l'espace sera effacé. */
  expiresAt: string;
  cards: CardView[];
}

export interface SandboxOptions {
  lifetimeHours: number;
  /** Faux sur un PC sans e-mails réglés : le lien d'entrée est alors rendu à la page. */
  mail: boolean;
}

export interface EntryResponse {
  sent: boolean;
  link: string | null;
}

/** L'espace du visiteur, connu par son cookie : ni compte ni mot de passe. */
@Injectable({ providedIn: 'root' })
export class Space {
  private readonly http = inject(HttpClient);

  /** Undefined tant qu'on ne sait pas ; null sans espace ouvert. */
  readonly current = signal<SpaceView | null | undefined>(undefined);

  options(): Promise<SandboxOptions> {
    return firstValueFrom(this.http.get<SandboxOptions>('/api/options'));
  }

  async load(): Promise<SpaceView | null> {
    try {
      this.current.set(await firstValueFrom(this.http.get<SpaceView>('/api/space')));
    } catch (error) {
      if (!(error instanceof HttpErrorResponse && error.status === 401)) throw error;
      this.current.set(null);
    }
    return this.current() ?? null;
  }

  entry(email: string): Promise<EntryResponse> {
    return firstValueFrom(this.http.post<EntryResponse>('/api/entry', { email }));
  }

  async enter(token: string): Promise<void> {
    this.current.set(await firstValueFrom(this.http.post<SpaceView>('/api/enter', { token })));
  }

  /** L'adresse qui ouvre Kiwibi au nom du visiteur ; elle ne sert qu'une fois, dans la minute. */
  async kiwibiUrl(): Promise<string> {
    return (await firstValueFrom(this.http.post<{ url: string }>('/api/space/kiwibi', {}))).url;
  }

  /** Fait arriver un événement de la carte, comme si on bougeait devant elle. */
  async happen(profile: string, type: string): Promise<void> {
    await firstValueFrom(this.http.post(`/api/space/cards/${profile}/events`, { type }));
    await this.load();
  }

  /** Règle une mesure à la main ; la carte l'envoie aussitôt. */
  async measure(profile: string, code: string, value: number): Promise<void> {
    await firstValueFrom(this.http.put(`/api/space/cards/${profile}/measures/${code}`, { value }));
    await this.load();
  }

  async touch(profile: string, touch: Touch): Promise<void> {
    await firstValueFrom(this.http.post(`/api/space/cards/${profile}/${touch}`, {}));
    await this.load();
  }

  async erase(): Promise<void> {
    await firstValueFrom(this.http.delete('/api/space'));
    this.current.set(null);
  }
}
