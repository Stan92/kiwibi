import { Component, effect, input, model, signal, untracked } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { toScreenshot } from '../core/help';
import { errorMessage } from '../core/errors';
import { t } from '../core/translation';

/**
 * Une capture d'écran jointe à un message. Notre bouton plutôt que le champ du navigateur, dont le texte
 * (« Choose File ») reste dans la langue du navigateur. L'image, réduite et sans ses informations, va dans `image` ;
 * remise à vide par la page (message parti), le choix s'efface aussi.
 */
@Component({
  selector: 'kiwibi-screenshot-picker',
  imports: [TranslatePipe],
  template: `
    <input #file type="file" hidden accept="image/png,image/jpeg,image/webp" [attr.aria-label]="label()" (change)="pick(file)" />
    <div class="d-flex flex-wrap align-items-center gap-2">
      <button type="button" class="btn btn-sm btn-outline-secondary" [attr.aria-label]="label()" (click)="file.click()">
        <i class="bi bi-image me-1" aria-hidden="true"></i>{{ 'Choisir une image' | translate }}
      </button>
      <span class="small text-secondary text-break">{{ name() ?? ('Aucune image' | translate) }}</span>
    </div>
    @if (note(); as text) {
      <div class="form-text">{{ text }}</div>
    }
  `,
})
export class ScreenshotPicker {
  readonly label = input.required<string>();
  readonly image = model<string | null>(null);

  protected readonly name = signal<string | null>(null);
  protected readonly note = signal<string | null>(null);

  constructor() {
    // Vidée par la page alors qu'une image était choisie : le message est parti.
    effect(() => {
      if (this.image() !== null || untracked(this.name) === null) return;
      untracked(() => {
        this.name.set(null);
        this.note.set(null);
      });
    });
  }

  protected async pick(input: HTMLInputElement): Promise<void> {
    const file = input.files?.[0];
    input.value = '';   // la même image peut être choisie de nouveau
    this.name.set(null);
    this.note.set(null);
    this.image.set(null);
    if (!file) return;
    try {
      const image = await toScreenshot(file);
      this.image.set(image);
      this.name.set(file.name);
      this.note.set(t('Capture prête, réduite et sans les informations du téléphone.'));
    } catch (error) {
      this.note.set(errorMessage(error));
    }
  }
}
