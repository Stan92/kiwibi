import { Entry, guideOf } from './compatible';

describe('compatible', () => {
  it('a un guide pour chaque façon d\'entrer dans Kiwibi', () => {
    const entries: Entry[] = ['card', 'plug', 'sensor', 'zigbee', 'machine', 'camera'];
    expect(entries.filter((entry) => !guideOf(entry))).toEqual([]);
    expect(guideOf('none')).toBeUndefined();
  });
});
