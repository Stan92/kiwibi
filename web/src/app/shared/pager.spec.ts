import { TestBed } from '@angular/core/testing';
import { Pager, pageNumbers } from './pager';

describe('pageNumbers', () => {
  it('montre toutes les pages tant qu’elles tiennent', () => {
    expect(pageNumbers(1, 1)).toEqual([1]);
    expect(pageNumbers(7, 7)).toEqual([1, 2, 3, 4, 5, 6, 7]);
  });

  it('saute des pages au-delà', () => {
    expect(pageNumbers(1, 37)).toEqual([1, 2, 3, 4, 5, null, 37]);
    expect(pageNumbers(5, 37)).toEqual([1, null, 4, 5, 6, null, 37]);
    expect(pageNumbers(34, 37)).toEqual([1, null, 33, 34, 35, 36, 37]);
  });

  it('montre toujours la page lue, sept cases en tout, sans doublon', () => {
    for (let page = 1; page <= 37; page++) {
      const numbers = pageNumbers(page, 37);
      const shown = numbers.filter((n) => n !== null);
      expect(numbers).toHaveLength(7);
      expect(shown).toContain(page);
      expect(new Set(shown).size).toBe(shown.length);
    }
  });
});

describe('Pager', () => {
  const create = async (current: number, total: number) => {
    const fixture = TestBed.createComponent(Pager);
    fixture.componentRef.setInput('label', 'appareils');
    fixture.componentRef.setInput('current', current);
    fixture.componentRef.setInput('total', total);
    fixture.componentRef.setInput('size', 10);
    await fixture.whenStable();
    return fixture;
  };
  const status = (f: { nativeElement: HTMLElement }) =>
    f.nativeElement.querySelector('[role=status]')!.textContent;

  it('dit ce qui est affiché, et laisse choisir une page', async () => {
    const fixture = await create(4, 37);
    expect(status(fixture)).toBe('31 à 37 sur 37');
    const chosen: number[] = [];
    fixture.componentInstance.choose.subscribe((page) => chosen.push(page));
    fixture.nativeElement.querySelector('[aria-label="Page 2"]').click();
    expect(chosen).toEqual([2]);
  });

  it('n’a pas de boutons pour une seule page', async () => {
    const fixture = await create(1, 1);
    expect(status(fixture)).toBe('1 résultat');
    expect(fixture.nativeElement.querySelector('nav')).toBeNull();
  });

  it('dit « Aucun résultat » plutôt que « 0 résultats »', async () => {
    const fixture = await create(1, 0);
    expect(status(fixture)).toBe('Aucun résultat');
  });
});
