import { Injectable, signal } from '@angular/core';
import { readChoice, saveChoice } from './storage';

const key = 'folded-cards';

/** Les cartes dont les objets sont cachés dans les listes. Gardé dans ce navigateur ; ouvertes par défaut. */
@Injectable({ providedIn: 'root' })
export class Folded {
  private readonly ids = signal<ReadonlySet<string>>(new Set(readChoice(key)?.split(' ').filter(Boolean)));

  has(device: string): boolean {
    return this.ids().has(device);
  }

  toggle(device: string): void {
    const ids = new Set(this.ids());
    if (!ids.delete(device)) ids.add(device);
    this.ids.set(ids);
    saveChoice(key, [...ids].join(' '));
  }
}
