import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Assistant, CommandProposal } from '../core/assistant';
import { Catalog, Order, Vocabulary } from '../core/catalog';
import { Live } from '../core/live';
import { DeviceCommand } from '../core/models';
import { Session } from '../core/session';
import { provideTestTranslation } from '../core/translation';
import { Toasts } from '../core/toasts';
import { CommandCard } from './command-card';

const volume = {
  code: 'volume', name: 'Volume', warning: null,
  parameters: [{ code: 'value', name: 'Volume', kind: 'number', required: true, min: 0, max: 100, choices: [], unit: '%' }],
} as Order;

describe('CommandCard', () => {
  const assistant = { accept: vi.fn(), refresh: vi.fn().mockResolvedValue(undefined), dismiss: vi.fn() };
  const show = (changes: Partial<CommandProposal['command']> = {}, state: CommandProposal['state'] = 'pending') => {
    TestBed.configureTestingModule({
      providers: [
        provideTestTranslation(),
        provideRouter([]), { provide: Assistant, useValue: assistant }, { provide: Live, useValue: { changes: signal(0) } },
        { provide: Catalog, useValue: { of: () => new Vocabulary([], [volume]) } }, { provide: Session, useValue: { canManage: () => true } },
      ],
    });
    const fixture = TestBed.createComponent(CommandCard);
    const set = (command: Partial<CommandProposal['command']>, now = state) => {
      fixture.componentRef.setInput('proposal', {
        id: 'p', state: now, rule: null, target: 'Montre', devices: [], same: null, change: null, scenario: null,
        command: { deviceId: 'd', type: 'volume', title: 'Volume, Montre', data: { value: '55' }, current: { value: '40' }, online: true, expired: false, sent: null, when: null, upcoming: [], ...command },
      });
      fixture.detectChanges();
    };
    set(changes);
    const element = fixture.nativeElement as HTMLElement;
    return { set, element, text: () => element.textContent!.replace(/\s+/g, ' '), button: () => element.querySelector('button') };
  };
  const done = { status: 'done' } as DeviceCommand;

  it('montre la valeur en vigueur et la nouvelle', () => {
    expect(show().text()).toContain('Volume : 40 % devient 55 %');
  });

  it('ne montre pas deux fois une valeur inchangée', () => {
    expect(show({ current: { value: '55' } }).text()).not.toContain('devient');
  });

  it('attend que l’appareil soit en ligne, et ne s’envoie plus une fois trop ancienne', () => {
    const card = show({ online: false });
    expect(card.button()!.disabled).toBe(true);
    card.set({ expired: true });
    expect(card.button()).toBeNull();
  });

  it('pour plus tard, montre les prochaines fois et se programme même hors ligne', () => {
    const card = show({
      online: false, when: { date: null, days: '1234567', time: '22:00', timeZone: Intl.DateTimeFormat().resolvedOptions().timeZone },
      upcoming: ['2026-12-20T21:00:00Z', '2026-12-21T21:00:00Z', '2026-12-22T21:00:00Z'],
    });
    expect(card.text()).toContain('Tous les jours à 22:00');
    expect(card.text()).toMatch(/Prochaines fois : 20.*, 21.*, 22/);
    expect(card.text()).not.toContain('devient');
    expect(card.button()!.textContent).toBe('Programmer');
    expect(card.button()!.disabled).toBe(false);
  });

  it('annonce la fin d’une commande envoyée d’ici si le volet est refermé, une seule fois, et pas celle d’une ancienne fiche', () => {
    assistant.accept.mockResolvedValue(undefined);
    const card = show();
    const toasts = TestBed.inject(Toasts);
    card.button()!.click();
    card.element.setAttribute('inert', '');
    card.set({ sent: done }, 'accepted');
    card.set({ sent: { ...done } }, 'accepted');
    expect(toasts.items().map((t) => t.text)).toEqual(['Volume, Montre']);

    TestBed.resetTestingModule();
    const old = show({}, 'accepted');
    old.element.setAttribute('inert', '');
    old.set({ sent: done }, 'accepted');
    expect(TestBed.inject(Toasts).items()).toEqual([]);
  });
});
