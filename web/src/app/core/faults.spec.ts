import { Fault, FaultDevice, byDay, faultName, lasted } from './faults';

const device = (name: string, element: string | null = null): FaultDevice =>
  ({ deviceId: name, name, element, placeId: 'p', placeName: 'Maison', what: 'Hors ligne', since: '', endedAt: null });
const fault = (since: string, ...devices: FaultDevice[]): Fault =>
  ({ id: since, kind: 'offline', cause: 'unknown', why: '', since, endedAt: null, instant: false, steps: [], times: 1, devices });

describe('journal des pannes', () => {
  it('dit combien de temps elle a duré', () => {
    const from = '2027-01-02T08:00:00Z';
    expect(['2027-01-02T08:00:10Z', '2027-01-02T08:45:00Z', '2027-01-02T10:10:00Z', '2027-01-05T08:00:00Z'].map((to) => lasted(from, to)))
      .toEqual(['1 min', '45 min', '2 h 10', '3 jours']);
  });

  it('nomme un appareil, un objet, ou combien sont tombés ensemble', () => {
    expect(faultName(fault('', device('Cave')))).toBe('Cave');
    expect(faultName(fault('', device('Passerelle', 'Lampe')))).toBe('Passerelle · Lampe');
    expect(faultName(fault('', device('Cave'), device('Salon')))).toBe('2 appareils');
  });

  it('se lit jour par jour', () => {
    const noon = (day: number) => new Date(2027, 0, day, 12).toISOString();
    expect(byDay([fault(noon(3)), fault(noon(2)), fault(noon(2))]).map((d) => d.faults.length)).toEqual([1, 2]);
  });
});
