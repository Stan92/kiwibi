import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Options } from '../../core/options';
import { Push } from '../../core/push';
import { provideTestTranslation } from '../../core/translation';
import { NotificationChoices, NotificationChoicesCard } from './notification-choices';

describe('e-mails et notifications', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<NotificationChoicesCard>;
  let page: HTMLElement;
  const active = signal(false);

  beforeEach(() => {
    active.set(false);
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(), provideHttpClientTesting(), provideTestTranslation(),
        { provide: Push, useValue: { active } },
        { provide: Options, useValue: { mail: () => true } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(NotificationChoicesCard);
    page = fixture.nativeElement;
  });

  const tick = async () => {
    fixture.detectChanges();
    await new Promise((resolve) => setTimeout(resolve));
    fixture.detectChanges();
  };
  const choices = (devices: number): NotificationChoices => ({
    devices,
    topics: [
      { topic: 'alerts', email: true, push: true, offersPush: true },
      { topic: 'trash', email: true, push: false, offersPush: false },
    ],
  });
  const box = (id: string) => page.querySelector<HTMLInputElement>(`#topic-${id}`)!;

  it('grise « Téléphone » sans appareil abonné, et la corbeille ne part que par e-mail', async () => {
    await tick();
    http.expectOne('/api/me/notifications').flush(choices(0));
    await tick();
    expect(box('alerts-email').checked).toBe(true);
    expect(box('alerts-push').disabled).toBe(true);
    expect(box('alerts-push').checked).toBe(false);   // rien ne part tant qu'aucun appareil n'est abonné
    expect(page.querySelector('#topic-trash-push')).toBeNull();
    expect(page.textContent).toContain('E-mail seulement');
    expect(page.textContent).toContain('activez d’abord'.replace('’', "'"));
  });

  it('enregistre aussitôt, et remet l’interrupteur si le serveur refuse', async () => {
    await tick();
    http.expectOne('/api/me/notifications').flush(choices(1));
    await tick();
    box('alerts-push').click();
    await tick();
    const refused = http.expectOne({ method: 'PUT', url: '/api/me/notifications/alerts' });
    expect(refused.request.body).toEqual({ email: true, push: false });
    refused.flush({ detail: 'Non.' }, { status: 400, statusText: 'Bad Request' });
    await tick();
    expect(box('alerts-push').checked).toBe(true);
    expect(page.querySelector('[role="alert"]')).not.toBeNull();
  });

  it('relit les choix quand les notifications de cet appareil changent', async () => {
    await tick();
    http.expectOne('/api/me/notifications').flush(choices(0));
    await tick();
    active.set(true);
    await tick();
    http.expectOne('/api/me/notifications').flush(choices(1));
    await tick();
    expect(box('alerts-push').disabled).toBe(false);
  });
});
