import { Injectable, Provider, effect, inject, signal, untracked } from '@angular/core';
import { Title } from '@angular/platform-browser';
import { RouterStateSnapshot, TitleStrategy } from '@angular/router';
import { t } from './translation';

/**
 * Le titre de l'onglet : le « title » d'une route est une clé (mark('Appareils - Kiwibi')), traduite ici,
 * et retraduite quand la langue change. Une page qui pose son propre titre (la fiche d'un appareil) le garde.
 * Pour app.config.ts, dans Kiwibi comme dans l'administration : providePageTitle().
 */
@Injectable({ providedIn: 'root' })
export class PageTitle extends TitleStrategy {
  private readonly title = inject(Title);
  private readonly key = signal<string | null>(null);
  /** Le dernier titre posé ici, pour savoir si une page l'a remplacé. */
  private shown = '';

  constructor() {
    super();
    effect(() => {
      const key = this.key();
      if (key === null) return;
      const text = t(key);
      untracked(() => {
        if (this.title.getTitle() === this.shown) this.show(text);
      });
    });
  }

  override updateTitle(snapshot: RouterStateSnapshot): void {
    const key = this.buildTitle(snapshot) ?? null;
    this.key.set(key);
    if (key !== null) this.show(t(key));
  }

  private show(text: string): void {
    this.shown = text;
    this.title.setTitle(text);
  }
}

/** Pour app.config.ts. */
export const providePageTitle = (): Provider => ({ provide: TitleStrategy, useExisting: PageTitle });
