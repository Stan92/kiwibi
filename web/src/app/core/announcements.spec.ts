import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { AnnouncementView, Announcements } from './announcements';
import { Live } from './live';

describe('annonce de l’équipe', () => {
  const later = new Date(Date.now() + 3_600_000).toISOString();
  const maintenance: AnnouncementView = { id: 'a', kind: 'maintenance', text: 'Samedi', endsAt: later, canHide: true, version: 'a-1' };
  const incident: AnnouncementView = { id: 'b', kind: 'incident', text: 'Retard', endsAt: later, canHide: false, version: 'b-1' };

  const start = () => {
    localStorage.clear();
    const handlers = new Map<string, (...args: unknown[]) => void>();
    const starts = signal(0);
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(), provideHttpClientTesting(),
        { provide: Live, useValue: { starts, on: (name: string, handler: (...args: unknown[]) => void) => handlers.set(name, handler) } },
      ],
    });
    const announcements = TestBed.inject(Announcements);
    const http = TestBed.inject(HttpTestingController);
    TestBed.tick();
    return { announcements, http, push: (a: AnnouncementView | null) => handlers.get('announcement')!(a), starts };
  };

  it('la demande en s’ouvrant puis la reçoit poussée par le serveur', () => {
    const { announcements, http, push } = start();
    http.expectOne('/api/announcement').flush(maintenance);
    expect(announcements.current()).toEqual(maintenance);
    push(incident);
    expect(announcements.current()).toEqual(incident);
    push(null);
    expect(announcements.current()).toBeNull();
  });

  it('la redemande après une reprise de la liaison', () => {
    const { http, starts } = start();
    http.expectOne('/api/announcement').flush(null);
    starts.set(1);
    TestBed.tick();
    http.expectOne('/api/announcement').flush(maintenance);
  });

  it('se masque jusqu’à ce qu’elle change, sauf un incident', () => {
    const { announcements, http, push } = start();
    http.expectOne('/api/announcement').flush(maintenance);
    announcements.hide();
    expect(announcements.current()).toBeNull();
    push({ ...maintenance, text: 'Dimanche', version: 'a-2' });
    expect(announcements.current()?.text).toBe('Dimanche');
    push(incident);
    announcements.hide();
    expect(announcements.current()).toEqual(incident);
  });
});
