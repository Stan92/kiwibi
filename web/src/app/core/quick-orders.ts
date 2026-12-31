import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Dialogs } from '../shared/dialogs';
import { Order, Values, summary } from './catalog';
import { errorMessage } from './errors';
import { locale } from './locale';
import { progress } from './events';
import { DeviceCommand, Page } from './models';
import { refreshOnChange } from './refresh';
import { Toasts } from './toasts';
import { t } from './translation';

/** Une commande partie d'ici : on attend ce que la carte en dit. */
interface Pending {
  device: string;
  id: string;
  text: string;
  settled?: (done: boolean) => void;
}

/** Les lumières d'une pièce, éteintes ensemble : une seule annonce, quand toutes les cartes ont répondu. */
interface Group {
  room: string;
  /** Les ordres dont on attend la réponse : leur identifiant, et le nom de la lampe. */
  waiting: Map<string, string>;
  missed: string[];
}

/**
 * Commander un appareil depuis l'accueil, sans ouvrir sa page : un favori, une lampe d'une pièce. Un message bref dit
 * ensuite ce que la carte a répondu. À fournir par le composant qui s'en sert : le suivi s'arrête avec lui.
 */
@Injectable()
export class QuickOrders {
  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);
  private readonly toasts = inject(Toasts);
  private readonly pending = signal<Pending[]>([]);
  private readonly groups = signal<Group[]>([]);
  readonly busy = signal(false);

  constructor() {
    refreshOnChange(() => {
      void this.follow();
      void this.followGroups();
    }, 1000);
  }

  /**
   * « Lampe · Marche ou arrêt : Allumer » ; « text » remplace ce qui suit le nom. Rend faux si rien n'est parti ;
   * sinon, « settled » dit plus tard si la carte l'a fait.
   */
  async send(
    device: { id: string; name: string }, order: Order, data: Values, text?: string, settled?: (done: boolean) => void,
  ): Promise<boolean> {
    const values = summary(order, data);
    const said = `${device.name} · ${text ?? (values ? t('{{order}} : {{values}}', { order: order.name, values }) : order.name)}`;
    const go = async () => {
      const sent = await firstValueFrom(
        this.http.post<DeviceCommand>(`/api/devices/${encodeURIComponent(device.id)}/commands`, { type: order.code, data }));
      this.pending.update((all) => [...all, { device: device.id, id: sent.id, text: said, settled }]);
    };
    if (order.warning) return this.dialogs.confirm(order.name, t('« {{device}} » : {{warning}}', { device: device.name, warning: order.warning }), order.name, go);
    if (this.busy()) return false;
    this.busy.set(true);
    try {
      await go();
      return true;
    } catch (error) {
      this.toasts.failure(t('{{order}} : {{reason}}', { order: order.name, reason: errorMessage(error) }));
      return false;
    } finally {
      this.busy.set(false);
    }
  }

  /** Éteint les lumières d'une pièce, ou celles sans pièce d'un lieu. */
  async lightsOut(room: string, placeId: string, roomId: string | null): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    try {
      const { sent, missed } = await firstValueFrom(
        this.http.post<{ sent: { command: string; name: string }[]; missed: string[] }>('/api/dashboard/lights-out', { placeId, roomId }));
      const group = { room, waiting: new Map(sent.map((one) => [one.command, one.name])), missed };
      if (sent.length) this.groups.update((all) => [...all, group]);
      else this.announce(group);
    } catch (error) {
      this.toasts.failure(t('{{order}} : {{reason}}', { order: room, reason: errorMessage(error) }));
    } finally {
      this.busy.set(false);
    }
  }

  private async followGroups(): Promise<void> {
    for (const group of this.groups()) {
      const states = await firstValueFrom(
        this.http.get<{ id: string; status: DeviceCommand['status'] }[]>('/api/commands', { params: { id: [...group.waiting.keys()] } })).catch(() => []);
      for (const { id, status } of states) {
        const name = group.waiting.get(id);
        if (!name || status === 'pending' || status === 'sent') continue;
        group.waiting.delete(id);
        if (status !== 'done') group.missed.push(name);
      }
      if (group.waiting.size || !this.groups().includes(group)) continue;
      this.groups.update((all) => all.filter((one) => one !== group));
      this.announce(group);
    }
  }

  private announce({ room, missed }: Group): void {
    if (missed.length) this.toasts.failure(t('{{room}} : sans succès pour {{names}}', { room, names: new Intl.ListFormat(locale()).format(missed) }));
    else this.toasts.success(t('{{room}} : lumières éteintes', { room }));
  }

  /** Ce que les cartes ont répondu : un message bref, comme sur la page d'un appareil. */
  private async follow(): Promise<void> {
    for (const wait of this.pending()) {
      const page = await firstValueFrom(this.http.get<Page<DeviceCommand>>(`/api/devices/${encodeURIComponent(wait.device)}/commands`))
        .catch(() => null);
      const command = page?.items.find((c) => c.id === wait.id);
      if (!command || command.status === 'pending' || command.status === 'sent') continue;
      // Une autre lecture, partie en même temps, l'a peut-être déjà annoncée.
      if (!this.pending().includes(wait)) continue;
      this.pending.update((all) => all.filter((p) => p !== wait));
      const done = command.status === 'done';
      if (done) this.toasts.success(wait.text);
      else this.toasts.failure(t('{{command}} : {{progress}}', { command: wait.text, progress: progress(command) }));
      wait.settled?.(done);
    }
  }
}
