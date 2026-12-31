import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { SwPush } from '@angular/service-worker';
import { BehaviorSubject } from 'rxjs';
import { Push, describeSubscription } from './push';
import { Session } from './session';

const browser = (endpoint: string) =>
  ({ endpoint, toJSON: () => ({ endpoint, keys: { p256dh: 'clé', auth: 'secret' } }) }) as unknown as PushSubscription;

describe('notifications sur cet appareil', () => {
  const subscription = new BehaviorSubject<PushSubscription | null>(null);
  const profile = signal<object | null>(null);
  const worker = {
    isEnabled: true, subscription,
    requestSubscription: vi.fn(async () => {
      subscription.next(browser('https://fcm.googleapis.com/fcm/send/a'));
      return subscription.value!;
    }),
    unsubscribe: vi.fn(async () => subscription.next(null)),
  };
  let http: HttpTestingController;
  let push: Push;
  let answer: NotificationPermission;

  beforeEach(() => {
    vi.stubGlobal('PushManager', class {});
    vi.stubGlobal('Notification', { permission: 'default', requestPermission: vi.fn(async () => answer) });
    subscription.next(null);
    profile.set({});
    answer = 'granted';
    worker.requestSubscription.mockClear();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(), provideHttpClientTesting(),
        { provide: SwPush, useValue: worker }, { provide: Session, useValue: { profile } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    push = TestBed.inject(Push);
  });
  afterEach(() => vi.unstubAllGlobals());

  it('dit au serveur où écrire, sans rien d\'autre', () => {
    expect(describeSubscription(browser('https://exemple'))).toEqual({ endpoint: 'https://exemple', p256dh: 'clé', auth: 'secret' });
  });

  it('s\'abonne avec la clé du serveur, puis le lui annonce', async () => {
    expect(push.supported).toBe(true);
    expect(push.active()).toBe(false);
    const enabling = push.enable();
    // L'accord est demandé avant toute attente : Safari le refuserait sinon.
    expect(Notification.requestPermission).toHaveBeenCalled();
    await vi.waitFor(() => http.expectOne('/api/me/push').flush({ publicKey: 'clé-du-serveur' }));
    await vi.waitFor(() => expect(worker.requestSubscription).toHaveBeenCalledWith({ serverPublicKey: 'clé-du-serveur' }));
    // S'abonner réveille aussi « redire au serveur » : une seule demande part, pas deux qui se gêneraient.
    await vi.waitFor(() => expect(push.active()).toBe(true));
    TestBed.tick();
    const announced = http.match((request) => request.method === 'PUT' && request.url === '/api/me/push');
    expect(announced.length).toBe(1);
    expect(announced[0].request.body).toEqual({ endpoint: 'https://fcm.googleapis.com/fcm/send/a', p256dh: 'clé', auth: 'secret' });
    announced[0].flush(null);
    await enabling;
    expect(push.active()).toBe(true);
  });

  it('explique un accord refusé, sans rien demander au serveur', async () => {
    answer = 'denied';
    await expect(push.enable()).rejects.toThrow("Les notifications n'ont pas été autorisées sur cet appareil.");
    expect(push.blocked()).toBe(true);
    http.expectNone('/api/me/push');
    expect(worker.requestSubscription).not.toHaveBeenCalled();
  });

  it('se désabonne du serveur avant de quitter le navigateur', async () => {
    subscription.next(browser('https://fcm.googleapis.com/fcm/send/b'));
    TestBed.tick();
    http.match('/api/me/push').forEach((request) => request.flush(null));   // l'appareil déjà abonné s'est redit au serveur
    const disabling = push.disable();
    const forget = http.expectOne('/api/me/push/forget');
    expect(forget.request.body).toEqual({ endpoint: 'https://fcm.googleapis.com/fcm/send/b' });
    expect(worker.unsubscribe).not.toHaveBeenCalled();
    forget.flush(null);
    await disabling;
    expect(worker.unsubscribe).toHaveBeenCalled();
    expect(push.active()).toBe(false);
  });

  it('ne dit rien au serveur tant que personne n\'est connecté', () => {
    profile.set(null);
    subscription.next(browser('https://fcm.googleapis.com/fcm/send/c'));
    TestBed.tick();
    http.expectNone('/api/me/push');
    profile.set({});
    TestBed.tick();
    http.expectOne('/api/me/push').flush(null);
  });
});
