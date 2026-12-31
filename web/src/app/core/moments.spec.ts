import { TestBed } from '@angular/core/testing';
import { Vocabulary } from './catalog';
import { MomentsDay, dayAround, linesOf, modeAt, nextLine, otherDay, stateAt, stateValue, valueAt } from './moments';
import { provideTestTranslation } from './translation';

const at = (hour: number, minute = 0): string => new Date(2026, 11, 30, hour, minute).toISOString();
const moment = (hour: number, minute = 0): number => Date.parse(at(hour, minute));
const point = (hour: number, minute: number, average: number) => ({ at: at(hour, minute), average, min: average, max: average });

const door = { deviceId: 'gate', element: 'd1', name: 'Porte du garage', signal: 'door.contact', before: 'closed', changes: [{ at: at(3, 3), value: 'open' }, { at: at(3, 25), value: 'closed' }] };
const words = new Vocabulary([], [], [{
  kind: 'door', name: 'Porte', category: 'contact', orders: [],
  states: [{ code: 'contact', name: 'Contact', kind: 'choice', choices: [{ code: 'open', name: 'Ouverte' }, { code: 'closed', name: 'Fermée' }] }],
} as never]);
const day: MomentsDay = {
  placeId: 'p', devices: [{ id: 'gate', name: 'Passerelle', contractAt: null, elements: [] }], measures: [], states: [door],
  mode: { before: 'night', changes: [{ at: at(7), from: 'night', to: 'present', origin: 'hours', by: null }] },
  events: [{ id: 'e', deviceId: 'gate', deviceName: 'Passerelle', placeId: 'p', type: 'offline', signal: null, data: {}, at: at(12) }],
  commands: [], alerts: [], runs: [{ scenarioId: 's', name: 'Le soir', at: at(20), back: false, result: 'failed' }], photos: [], partial: false,
};

describe('Revoir un moment', () => {
  beforeEach(() => TestBed.configureTestingModule({ providers: [provideTestTranslation()] }));

  it('donne la dernière mesure, sauf si elle est trop ancienne', () => {
    const points = [point(3, 0, 18), point(3, 10, 17)];
    expect(valueAt(points, moment(2, 59))).toBeNull();
    expect(valueAt(points, moment(3, 5))).toBe(18);
    expect(valueAt(points, moment(3, 40))).toBe(17);
    expect(valueAt(points, moment(3, 41))).toBeNull();
  });

  it('dit si la porte était ouverte, et le mode de la maison', () => {
    expect([moment(3, 2), moment(3, 3), moment(4)].map((m) => stateValue(door, stateAt(door, m)!, words))).toEqual(['Fermée', 'Ouverte', 'Fermée']);
    expect(stateAt({ ...door, before: null }, moment(1))).toBeNull();
    expect([moment(6), moment(8)].map((m) => modeAt(day.mode!, m))).toEqual(['night', 'present']);
  });

  it('range tout dans l’ordre, et saute d’un repère à l’autre', () => {
    const lines = linesOf(day, () => words, () => []);
    expect(lines.map((l) => l.title)).toEqual(['Porte du garage : Ouverte', 'Porte du garage : Fermée', 'Mode de la maison : Présent', 'Hors ligne', 'Automatisme « Le soir »']);
    expect(lines.filter((l) => l.alert).map((l) => l.key)).toEqual(['e', expect.stringContaining('s/')]);
    // Dans la même minute, on y est déjà.
    expect(nextLine(lines, moment(3, 3) + 59_999, 1)!.at).toBe(moment(3, 25));
    expect(nextLine(lines, moment(3, 25), -1)!.at).toBe(moment(3, 3));
    expect(nextLine(lines, moment(20), 1)).toBeUndefined();
  });

  it('garde la même heure en changeant de jour', () => {
    expect(otherDay(moment(3, 12), 1)).toBe(new Date(2026, 11, 31, 3, 12).getTime());
    const { from, to } = dayAround(moment(3, 12));
    expect([new Date(from).getHours(), to - from]).toEqual([0, 24 * 3_600_000]);
  });
});
