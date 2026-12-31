import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Profile } from '../../core/models';
import { Push } from '../../core/push';
import { Assistant } from '../../core/assistant';
import { Session } from '../../core/session';
import { provideTestTranslation } from '../../core/translation';
import { Account } from './account';

describe('compte', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<Account>;
  let page: HTMLElement;
  const isSuper = signal(false);
  const reload = vi.fn(async () => {});

  beforeEach(() => {
    isSuper.set(false);
    reload.mockClear();
    const profile = { displayName: 'Dominique', email: 'd@example.com', accountName: 'Famille', role: 'user' } as Profile;
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]), provideHttpClient(), provideHttpClientTesting(), provideTestTranslation(), Assistant,
        { provide: Session, useValue: { isSuper, signedIn: () => true, sandbox: () => false, profile: signal(profile), reload } },
        // Ce navigateur d'essai ne sait pas recevoir de notifications.
        { provide: Push, useValue: { supported: false } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(Account);
    page = fixture.nativeElement;
  });

  const tick = async () => {
    fixture.detectChanges();
    await new Promise((resolve) => setTimeout(resolve));
    fixture.detectChanges();
  };
  const session = (id: string, current = false) => ({
    id, browser: null, createdAt: '2026-12-01T10:00:00Z', lastUsedAt: '2026-12-01T10:00:00Z', current,
  });
  const submit = (button: string) =>
    [...page.querySelectorAll('button')].find((b) => b.textContent!.trim() === button)!.click();

  it('montre ce navigateur en premier, et dix par page', async () => {
    await tick();
    http.expectOne('/api/me/two-factor').flush({ enabled: true, recoveryCodesLeft: 2 });
    http.expectOne('/api/me/sessions').flush([...Array.from({ length: 10 }, (_, i) => session(`s${i}`)), session('moi', true)]);
    await tick();
    const rows = page.querySelectorAll('.kb-events li');
    expect(rows).toHaveLength(10);
    expect(rows[0].textContent).toContain('Ce navigateur');
    expect(rows[0].querySelector('button')).toBeNull();
    expect(page.textContent).toContain('Il reste peu de codes de secours');
  });

  it('ne propose de changer d’adresse que si les e-mails sont réglés', async () => {
    await tick();
    const links = () => [...page.querySelectorAll('button')].filter((b) => b.textContent!.trim() === 'Changer');
    expect(links()).toHaveLength(0);
    http.expectOne('/api/auth/options').flush({ registrationOpen: false, mail: true });
    await tick();
    expect(links()).toHaveLength(1);
  });

  it('n’envoie le nom du compte que pour le super administrateur', async () => {
    await tick();
    expect(page.querySelector('#account-name')).toBeNull();
    submit('Enregistrer');
    const request = http.expectOne({ method: 'PUT', url: '/api/me' });
    expect(request.request.body).toEqual({ displayName: 'Dominique', accountName: null });
    request.flush(null);
    await tick();
    expect(reload).toHaveBeenCalled();
    expect(page.textContent).toContain('Modifications enregistrées.');

    isSuper.set(true);
    await tick();
    submit('Enregistrer');
    expect(http.expectOne({ method: 'PUT', url: '/api/me' }).request.body.accountName).toBe('Famille');
  });

  it('explique un mot de passe refusé et garde la saisie', async () => {
    await tick();
    const [input, again] = ['#new-password', '#new-password-again'].map((id) => page.querySelector<HTMLInputElement>(id)!);
    for (const field of [input, again]) {
      field.value = 'Motdepass1!';
      field.dispatchEvent(new Event('input'));
    }
    submit('Changer le mot de passe');
    http.expectOne('/api/me/password').flush({ detail: 'Mot de passe actuel incorrect.' }, { status: 400, statusText: 'Bad Request' });
    await tick();
    expect(page.querySelector('[role=alert]')!.textContent).toContain('Mot de passe actuel incorrect.');
    expect(input.value).toBe('Motdepass1!');
  });
});
