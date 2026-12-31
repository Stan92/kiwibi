import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, provideRouter } from '@angular/router';
import { provideTestTranslation } from '../../core/translation';
import { Unsubscribe } from './unsubscribe';

describe('ne plus recevoir ces e-mails', () => {
  let http: HttpTestingController;

  const open = async (fragment: string | null) => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]), provideHttpClient(), provideHttpClientTesting(), provideTestTranslation(),
        { provide: ActivatedRoute, useValue: { snapshot: { fragment } } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(Unsubscribe);
    fixture.detectChanges();
    const tick = async () => { await new Promise((r) => setTimeout(r)); fixture.detectChanges(); };
    return { page: fixture.nativeElement as HTMLElement, tick };
  };
  const button = (page: HTMLElement, text: string) =>
    [...page.querySelectorAll('button')].find((b) => b.textContent!.trim() === text);

  it('coupe aussitôt la catégorie du lien, puis « Annuler » la remet', async () => {
    const { page, tick } = await open('jeton-1');
    const sent = http.expectOne((r) => r.url === '/api/unsubscribe' && r.params.get('token') === 'jeton-1');
    expect(sent.request.method).toBe('POST');
    sent.flush({ list: 'alerts' });
    await tick();
    expect(page.textContent).toContain('Vous ne recevrez plus les e-mails « Alertes ».');

    button(page, 'Annuler')!.click();
    http.expectOne((r) => r.url === '/api/unsubscribe/undo').flush({ list: 'alerts' });
    await tick();
    expect(page.textContent).toContain('Les e-mails « Alertes » reviennent.');
    expect(button(page, 'Annuler')).toBeUndefined();
  });

  it('le bulletin ne propose pas « Annuler »', async () => {
    const { page, tick } = await open('jeton-2');
    http.expectOne((r) => r.url === '/api/unsubscribe').flush({ list: 'bulletin' });
    await tick();
    expect(page.textContent).toContain('Vous ne recevrez plus le bulletin.');
    expect(button(page, 'Annuler')).toBeUndefined();
  });

  it('dit pourquoi un lien est refusé, et n’envoie rien sans jeton', async () => {
    const refused = await open('faux');
    http.expectOne((r) => r.url === '/api/unsubscribe').flush({ detail: "Ce lien n'est pas valable." }, { status: 400, statusText: 'Bad Request' });
    await refused.tick();
    expect(refused.page.querySelector('[role="alert"]')).not.toBeNull();
    TestBed.resetTestingModule();

    const empty = await open(null);
    http.expectNone('/api/unsubscribe');
    expect(empty.page.textContent).toContain('Ce lien est incomplet.');
  });
});
