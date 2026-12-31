import { signal } from '@angular/core';
import { freshIn } from './fresh';

describe('freshIn', () => {
  it('ne montre que ce qui est arrivé depuis le repère, en premier', () => {
    const ids = signal(['a', 'b']);
    const fresh = freshIn(ids);
    expect(fresh.is('a')).toBe(false);
    fresh.mark();
    ids.set(['a', 'b', 'c']);
    expect(ids().filter(fresh.is)).toEqual(['c']);
    expect(fresh.first(ids(), (id) => id)).toEqual(['c', 'a', 'b']);
    fresh.mark();
    expect(fresh.is('c')).toBe(false);
  });
});
