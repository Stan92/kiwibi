import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideTestTranslation } from '../core/translation';
import { DateField } from './date-field';

@Component({ imports: [DateField], template: `<kiwibi-date fieldId="day" [(value)]="day" />` })
class Host {
  readonly day = signal('');
}

describe('champ de date', () => {
  beforeEach(() => TestBed.configureTestingModule({ providers: [provideTestTranslation()] }));

  async function open() {
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();
    const field = (fixture.nativeElement as HTMLElement).querySelector('input')!;
    const write = async (text: string) => {
      field.value = text;
      field.dispatchEvent(new Event('change'));
      await fixture.whenStable();
    };
    return { field, write, day: fixture.componentInstance.day };
  }

  it('garde une date tapée', async () => {
    const { field, write, day } = await open();
    await write('24/12/2026');
    expect(day()).toBe('2026-12-24');
    expect(field.value).toBe('24/12/2026');
  });

  it("se vide si le texte n'est pas une date, comme une adresse mise par le navigateur", async () => {
    const { field, write, day } = await open();
    await write('personne@example.com');
    expect(field.value).toBe('');
    expect(day()).toBe('');

    await write('24/12/2026');
    await write('bientôt');
    expect(field.value).toBe('');
    expect(day()).toBe('');
  });
});
