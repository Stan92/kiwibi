import { HttpClient } from '@angular/common/http';
import { Injectable, computed, effect, inject, signal, untracked } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { SwPush } from '@angular/service-worker';
import { firstValueFrom } from 'rxjs';
import { PageError } from './errors';
import { Session } from './session';
import { t } from './translation';

/** Ce que le navigateur donne en s'abonnant : où lui écrire, et de quoi chiffrer pour lui seul. */
export function describeSubscription(subscription: PushSubscription): { endpoint: string; p256dh: string; auth: string } {
  const { endpoint, keys } = subscription.toJSON();
  return { endpoint: endpoint ?? '', p256dh: keys?.['p256dh'] ?? '', auth: keys?.['auth'] ?? '' };
}

/** Les notifications sur cet appareil : elles arrivent même quand Kiwibi est fermé. */
@Injectable({ providedIn: 'root' })
export class Push {
  private readonly http = inject(HttpClient);
  private readonly worker = inject(SwPush);
  private readonly session = inject(Session);

  /** Faux sur un navigateur qui ne sait pas, ou sur un iPhone tant que Kiwibi n'est pas sur l'écran d'accueil. */
  readonly supported = this.worker.isEnabled && 'PushManager' in globalThis && 'Notification' in globalThis;
  private readonly subscription = toSignal(this.worker.subscription, { initialValue: null });
  readonly active = computed(() => !!this.subscription());
  /** La personne a refusé : seul le réglage du navigateur peut y revenir. */
  readonly blocked = signal(this.supported && Notification.permission === 'denied');

  constructor() {
    // L'abonnement vit avec la connexion : après s'être reconnecté, cet appareil le redit au serveur.
    effect(() => {
      const [subscription, profile] = [this.subscription(), this.session.profile()];
      if (subscription && profile) untracked(() => void this.register(subscription).catch(() => undefined));
    });
  }

  /** À appeler directement dans le geste de la personne (un clic), sans rien attendre avant. */
  async enable(): Promise<void> {
    // L'accord d'abord, et tout de suite : Safari ne le demande que pendant le geste, pas après une attente.
    const permission = await Notification.requestPermission();
    this.blocked.set(permission === 'denied');
    if (permission !== 'granted') throw new PageError(t('Les notifications n\'ont pas été autorisées sur cet appareil.'));

    const { publicKey } = await firstValueFrom(this.http.get<{ publicKey: string }>('/api/me/push'));
    let subscription: PushSubscription;
    try {
      subscription = await this.worker.requestSubscription({ serverPublicKey: publicKey });
    } catch (error) {
      // Le navigateur ou son service de notification a refusé : sa raison, en anglais, aide au moins à chercher.
      throw new PageError(t('Cet appareil n\'a pas pu s\'abonner aux notifications. {{reason}}', { reason: error instanceof Error ? error.message : '' }).trim());
    }
    await this.register(subscription);
  }

  async disable(): Promise<void> {
    const subscription = this.subscription();
    if (!subscription) return;
    await firstValueFrom(this.http.post('/api/me/push/forget', { endpoint: subscription.endpoint }));
    await this.worker.unsubscribe();
  }

  test(): Promise<unknown> {
    return firstValueFrom(this.http.post('/api/me/push/test', null));
  }

  /** L'annonce en cours : s'abonner et « redire au serveur » arrivent au même instant, une seule demande doit partir. */
  private announcing: { endpoint: string; sent: Promise<unknown> } | null = null;

  private register(subscription: PushSubscription): Promise<unknown> {
    if (this.announcing?.endpoint === subscription.endpoint) return this.announcing.sent;
    const sent = firstValueFrom(this.http.put('/api/me/push', describeSubscription(subscription))).finally(() => {
      if (this.announcing?.sent === sent) this.announcing = null;
    });
    this.announcing = { endpoint: subscription.endpoint, sent };
    return sent;
  }
}
