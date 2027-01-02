import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Favorite, Favorites } from './favorites';
import { Toasts } from './toasts';

const lamp: Favorite = {
  id: 'f1', deviceId: 'd1', deviceName: 'Lampe', placeId: 'p1', online: true, contractAt: null, state: {},
  type: 'switch', elementId: null, element: null, kind: { category: 'light', icon: 'bi-lightbulb', color: 'switch' },
};

describe('Favorites', () => {
  let http: HttpTestingController;
  let favorites: Favorites;
  const said: string[] = [];
  let offered: { run: () => unknown } | null = null;

  const settle = async () => {
    TestBed.tick();
    await new Promise((resolve) => setTimeout(resolve));
    TestBed.tick();
  };

  beforeEach(async () => {
    said.length = 0;
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(), provideHttpClientTesting(),
        { provide: Toasts, useValue: { success: (t: string) => said.push(t), failure: (t: string) => said.push(`! ${t}`), offer: (t: string, action: { run: () => unknown }) => { said.push(t); offered = action; } } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    favorites = TestBed.inject(Favorites);
    await settle();
    http.expectOne('/api/favorites').flush([lamp]);
    await settle();
  });

  it('reconnaît un ordre gardé, et le distingue d’une ampoule du même appareil', () => {
    expect(favorites.has('d1', 'switch')).toBe(true);
    expect(favorites.has('d1', 'switch', 'salon')).toBe(false);
    expect(favorites.has('d2', 'switch')).toBe(false);
  });

  it('retire ce qui est gardé, ajoute le reste, puis relit la liste', async () => {
    const removing = favorites.toggle('d1', 'switch', null, 'Marche ou arrêt');
    http.expectOne({ method: 'DELETE', url: '/api/favorites/f1' }).flush(null);
    await removing;
    await settle();
    http.expectOne('/api/favorites').flush([]);
    await settle();
    expect(favorites.has('d1', 'switch')).toBe(false);

    const adding = favorites.toggle('d1', 'light', 'salon', 'Salon');
    const sent = http.expectOne({ method: 'POST', url: '/api/favorites' });
    expect(sent.request.body).toEqual({ deviceId: 'd1', type: 'light', element: 'salon' });
    sent.flush({ id: 'f2', onHome: true });
    await adding;
    expect(offered).toBeNull();
    expect(said).toEqual(['« Marche ou arrêt » retiré des favoris', '« Salon » ajouté aux favoris']);
  });

  it("propose de le mettre sur l'accueil à qui choisit ses favoris un par un", async () => {
    const adding = favorites.toggle('d1', 'light', 'salon', 'Salon');
    http.expectOne({ method: 'POST', url: '/api/favorites' }).flush({ id: 'f2', onHome: false });
    await adding;
    offered!.run();
    http.expectOne({ method: 'POST', url: '/api/me/home/favorites/f2' }).flush(null);
    await settle();
    expect(said).toEqual(['« Salon » ajouté aux favoris', '« Salon » est sur votre accueil']);
  });
});
