import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Type } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, provideRouter } from '@angular/router';
import { Announcements } from '../../core/announcements';
import { Session } from '../../core/session';
import { provideTestTranslation } from '../../core/translation';
import { ConfirmEmail } from './confirm-email';
import { ForgottenPassword } from './forgotten-password';
import { ResetPassword } from './reset-password';

describe('pages ouvertes depuis un e-mail', () => {
  const session = { signedIn: () => false, forget: vi.fn(), reload: vi.fn() };
  let http: HttpTestingController;

  const open = (type: Type<unknown>) => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]), provideHttpClient(), provideHttpClientTesting(), provideTestTranslation(),
        { provide: Session, useValue: session },
        { provide: Announcements, useValue: { current: () => null, hide: vi.fn() } },
        { provide: ActivatedRoute, useValue: { snapshot: { fragment: 'jeton' } } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(type);
    const page: HTMLElement = fixture.nativeElement;
    const tick = async () => {
      fixture.detectChanges();
      await new Promise((resolve) => setTimeout(resolve));
      fixture.detectChanges();
    };
    const fill = (selector: string, value: string) => {
      const field = page.querySelector<HTMLInputElement>(selector)!;
      field.value = value;
      field.dispatchEvent(new Event('input'));
    };
    const press = () => page.querySelector<HTMLButtonElement>('button.btn-primary')!.click();
    return { page, tick, fill, press };
  };

  it('ne dit pas si l’adresse demandée est connue', async () => {
    const { page, tick, fill, press } = open(ForgottenPassword);
    await tick();
    fill('#email', 'd@example.com');
    press();
    const request = http.expectOne('/api/auth/password/forgotten');
    expect(request.request.body).toEqual({ email: 'd@example.com' });
    request.flush(null);
    await tick();
    expect(page.textContent).toContain('Si d@example.com correspond à un compte');
  });

  it('envoie le jeton dans le corps, puis oublie la session', async () => {
    const { page, tick, fill, press } = open(ResetPassword);
    await tick();
    fill('#password', 'Un-mot-2-passe');
    press();
    await tick();
    http.expectNone('/api/auth/password/reset'); // pas encore confirmé
    fill('#password-again', 'Un-mot-2-passe');
    press();
    const request = http.expectOne('/api/auth/password/reset');
    expect(request.request.body).toEqual({ token: 'jeton', password: 'Un-mot-2-passe' });
    request.flush(null);
    await tick();
    expect(session.forget).toHaveBeenCalled();
    expect(page.textContent).toContain('Se connecter');
  });

  it('ne confirme une adresse qu’après un appui', async () => {
    const { page, tick, press } = open(ConfirmEmail);
    await tick();
    http.expectNone('/api/auth/email/confirm');
    press();
    http.expectOne('/api/auth/email/confirm').flush({ title: 'Ce lien est périmé.' }, { status: 400, statusText: 'Bad Request' });
    await tick();
    expect(page.querySelector('[role=alert]')).not.toBeNull();
  });
});
