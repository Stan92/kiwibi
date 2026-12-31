import { DOCUMENT, Injectable, effect, inject, signal } from '@angular/core';
import { readChoice, saveChoice } from './storage';

export type ThemeChoice = 'auto' | 'light' | 'dark';
export type TextSize = 'normal' | 'large' | 'huge';
export type Contrast = 'normal' | 'strong';

/** Clair ou sombre, taille du texte et contraste. Ces choix sont gardés dans ce navigateur. */
@Injectable({ providedIn: 'root' })
export class Theme {
  private readonly document = inject(DOCUMENT);
  private readonly system = this.document.defaultView?.matchMedia?.('(prefers-color-scheme: dark)');
  private readonly systemDark = signal(this.system?.matches ?? false);

  readonly choice = signal<ThemeChoice>(this.read());
  readonly size = signal(among<TextSize>('text', ['large', 'huge'], 'normal'));
  /** Sans choix, celui que l'appareil demande déjà. */
  readonly contrast = signal(among<Contrast>('contrast', ['normal', 'strong'],
    this.document.defaultView?.matchMedia?.('(prefers-contrast: more)').matches ? 'strong' : 'normal'));

  constructor() {
    this.system?.addEventListener('change', (event) => this.systemDark.set(event.matches));
    effect(() => {
      const choice = this.choice();
      const dark = choice === 'dark' || (choice === 'auto' && this.systemDark());
      this.document.documentElement.dataset['bsTheme'] = dark ? 'dark' : 'light';
    });
    effect(() => (this.document.documentElement.dataset['kbText'] = this.size()));
    effect(() => (this.document.documentElement.dataset['kbContrast'] = this.contrast()));
  }

  choose(choice: ThemeChoice): void {
    this.choice.set(choice);
    saveChoice('theme', choice);
  }

  resize(size: TextSize): void {
    this.size.set(size);
    saveChoice('text', size);
  }

  strengthen(contrast: Contrast): void {
    this.contrast.set(contrast);
    saveChoice('contrast', contrast);
  }

  private read(): ThemeChoice {
    const saved = readChoice('theme');
    return saved === 'light' || saved === 'dark' ? saved : 'auto';
  }
}

/** Le choix gardé, s'il fait partie de ceux d'aujourd'hui. */
function among<T extends string>(name: string, choices: readonly T[], otherwise: T): T {
  return choices.find((c) => c === readChoice(name)) ?? otherwise;
}
