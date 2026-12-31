import { groupPauses, nextMorning, pauseText } from './pauses';

const at = (day: number, hour: number, minute = 0) => new Date(2026, 11, day, hour, minute);

describe('pause', () => {
  it('dit sa fin simplement', () => {
    expect(pauseText(at(29, 19, 5), at(29, 18, 5))).toBe("En pause jusqu'à 19:05");
    expect(pauseText(at(30, 7), at(29, 23, 50))).toBe("En pause jusqu'à demain, 07:00");
    expect(pauseText(new Date(2027, 0, 6, 7), at(29, 12))).toBe("En pause jusqu'au mercredi 6 janvier, 07:00");
  });

  it("comprend « le matin » comme une personne, même après minuit", () => {
    expect(nextMorning(at(29, 22))).toEqual(at(30, 7));
    expect(nextMorning(at(29, 1))).toEqual(at(29, 7));
    expect(nextMorning(at(29, 6, 30))).toEqual(at(30, 7));
  });

  it('réunit les lieux mis en pause ensemble', () => {
    const until = at(30, 7).toISOString();
    const groups = groupPauses([
      { placeId: 'a', placeName: 'Bureau', until, by: 'Camille' }, { placeId: 'b', placeName: 'Maison', until, by: 'Camille' },
      { placeId: 'c', placeName: 'Serre', until: at(29, 20).toISOString(), by: null },
    ]);
    expect(groups.map((g) => g.places.map((p) => p.name))).toEqual([['Serre'], ['Bureau', 'Maison']]);
  });
});
