import { Entry } from './compatible';
import { guides } from './guides';

describe('compatible', () => {
  it('a un guide pour chaque façon d\'entrer dans Kiwibi', () => {
    const entries: Entry[] = ['card', 'plug', 'sensor', 'zigbee', 'machine', 'camera'];
    expect(entries.filter((entry) => !guides.some((guide) => guide.code === entry))).toEqual([]);
  });
});
