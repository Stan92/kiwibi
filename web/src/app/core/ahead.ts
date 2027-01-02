import { effect, signal, untracked } from '@angular/core';

/** Ce que l'on vient de choisir, montré d'avance. */
interface Choice {
  /** L'état annoncé au moment du choix. */
  base: boolean | null;
  on: boolean;
  /** Pas encore confirmé par la carte. */
  waiting: boolean;
}

/**
 * Des interrupteurs qui bougent tout de suite, sans attendre la carte. Le choix s'efface dès qu'elle annonce un
 * changement, ou refuse. « states » : l'état annoncé de chacun, autant de fois qu'il est lu (un favori, sa pièce) : ces
 * lectures n'arrivent pas ensemble, et le choix tient jusqu'à la dernière. À créer dans un composant.
 */
export class Ahead {
  private readonly all = signal<Record<string, Choice>>({});

  constructor(states: () => Map<string, (boolean | null)[]>) {
    effect(() => {
      const now = states();
      // La carte a parlé : c'est elle qui a raison.
      untracked(() => this.all.update((all) => {
        const kept = Object.entries(all).filter(([key, { base }]) => now.get(key)?.includes(base));
        return kept.length === Object.keys(all).length ? all : Object.fromEntries(kept);
      }));
    });
  }

  of(key: string): Choice | undefined {
    return this.all()[key];
  }

  /** « send » rend faux si rien n'est parti, et dit plus tard à « settled » si la carte l'a fait. */
  async choose(key: string, base: boolean | null, on: boolean, send: (settled: (done: boolean) => void) => Promise<boolean>): Promise<void> {
    this.all.update((all) => ({ ...all, [key]: { base, on, waiting: true } }));
    if (!(await send((done) => (done ? this.confirm(key) : this.forget(key))))) this.forget(key);
  }

  private confirm(key: string): void {
    this.all.update((all) => (all[key] ? { ...all, [key]: { ...all[key], waiting: false } } : all));
  }

  private forget(key: string): void {
    this.all.update(({ [key]: _, ...others }) => others);
  }
}
