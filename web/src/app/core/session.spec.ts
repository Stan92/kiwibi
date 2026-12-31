import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { authInterceptor } from './auth.interceptor';
import { Profile } from './models';
import { Session } from './session';

const profile: Profile = {
  displayName: 'Camille', email: 'camille@example.com', accountName: 'Maison',
  role: 'administrator', twoFactorEnabled: false, language: 'fr', id: 'u1', avatarAt: null,
};
const signIn = (token: string, seconds = 600) => ({
  twoFactorRequired: false, accessToken: token, expiresAt: new Date(Date.now() + seconds * 1000).toISOString(),
});
/** Laisse passer les promesses en attente. */
const settle = () => new Promise((resolve) => setTimeout(resolve));

describe('Session', () => {
  let http: HttpTestingController;
  let client: HttpClient;
  let session: Session;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting(),
      ],
    });
    http = TestBed.inject(HttpTestingController);
    client = TestBed.inject(HttpClient);
    session = TestBed.inject(Session);
  });
  afterEach(() => http.verify());

  const login = async (seconds?: number) => {
    const done = session.login('camille@example.com', 'secret');
    http.expectOne('/api/auth/login').flush(signIn('premier', seconds));
    await settle();
    // Un jeton presque expiré est renouvelé avant même de lire le profil.
    if (seconds) {
      http.expectOne('/api/auth/refresh').flush(signIn('premier'));
      await settle();
    }
    http.expectOne('/api/me').flush(profile);
    return done;
  };
  const bearer = (url: string) => {
    const request = http.expectOne(url);
    return { request, token: request.request.headers.get('Authorization') };
  };

  it('joint le jeton, et connaît les droits', async () => {
    expect(await login()).toBe(false);
    expect([session.canManage(), session.isSuper()]).toEqual([true, false]);
    client.get('/api/places').subscribe();
    await settle();
    const { request, token } = bearer('/api/places');
    expect(token).toBe('Bearer premier');
    request.flush([]);
  });

  it('attend le second code sans connecter', async () => {
    const asked = session.login('camille@example.com', 'secret');
    http.expectOne('/api/auth/login').flush({ twoFactorRequired: true, accessToken: null, expiresAt: null });
    expect(await asked).toBe(true);
    expect(session.signedIn()).toBe(false);
  });

  it('renouvelle à temps un jeton qui va expirer', async () => {
    await login(10);
    expect(session.signedIn()).toBe(true);
  });

  it('renouvelle une seule fois pour plusieurs demandes refusées, puis les refait', async () => {
    await login();
    const answers: unknown[] = [];
    client.get('/api/places').subscribe((a) => answers.push(a));
    client.get('/api/users').subscribe((a) => answers.push(a));
    await settle();
    const refused = { status: 401, statusText: 'Unauthorized' };
    http.expectOne('/api/places').flush(null, refused);
    http.expectOne('/api/users').flush(null, refused);
    http.expectOne('/api/auth/refresh').flush(signIn('second'));
    await settle();
    for (const url of ['/api/places', '/api/users']) {
      const { request, token } = bearer(url);
      expect(token).toBe('Bearer second');
      request.flush(url);
    }
    expect(answers).toEqual(['/api/places', '/api/users']);
  });

  it('revient à la connexion quand la session est finie', async () => {
    await login();
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    let failed = false;
    client.get('/api/places').subscribe({ error: () => (failed = true) });
    await settle();
    const refused = { status: 401, statusText: 'Unauthorized' };
    http.expectOne('/api/places').flush(null, refused);
    http.expectOne('/api/auth/refresh').flush(null, refused);
    await settle();
    expect([failed, session.signedIn()]).toEqual([true, false]);
    expect(navigate).toHaveBeenCalledWith(['/login'], { queryParams: { returnUrl: '/' } });
  });

  it('ne déconnecte pas pour une simple panne du serveur', async () => {
    await login();
    client.get('/api/places').subscribe({ error: () => {} });
    await settle();
    http.expectOne('/api/places').flush(null, { status: 401, statusText: 'Unauthorized' });
    http.expectOne('/api/auth/refresh').flush(null, { status: 503, statusText: 'Unavailable' });
    await settle();
    expect(session.signedIn()).toBe(true);
  });
});
