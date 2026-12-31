import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Assistant } from '../../core/assistant';
import { Live } from '../../core/live';
import { Profile } from '../../core/models';
import { Session } from '../../core/session';
import { provideTestTranslation } from '../../core/translation';
import { Alerts } from './alerts';

describe('alertes', () => {
  const changes = signal(0);
  let http: HttpTestingController;

  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] });
    changes.set(0);
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]), provideHttpClient(), provideHttpClientTesting(), provideTestTranslation(), Assistant,
        { provide: Live, useValue: { changes } },
        {
          provide: Session,
          useValue: { canManage: () => true, isSuper: () => true, signedIn: () => true, profile: signal({} as Profile) },
        },
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => vi.useRealTimers());

  it("une alerte ouverte pendant une lecture apparaît quand même : la liste et le compteur sont relus ensuite", async () => {
    const fixture = TestBed.createComponent(Alerts);
    const wait = async (ms = 0) => {
      fixture.detectChanges();
      await vi.advanceTimersByTimeAsync(ms);
      fixture.detectChanges();
    };
    const asked = (path: string) => http.match((request) => request.url === path);
    await wait();
    const [list, count] = [asked('/api/alerts'), asked('/api/alerts/open')];
    expect([list.length, count.length]).toEqual([1, 1]);

    // L'alerte s'ouvre alors que les deux premières lectures, trop anciennes pour la voir, traînent encore.
    changes.set(1);
    await wait(3000);
    list[0].flush({ items: [], total: 0, number: 1, size: 10 });
    count[0].flush(0);
    await wait();

    expect([asked('/api/alerts').length, asked('/api/alerts/open').length]).toEqual([1, 1]);
  });
});
