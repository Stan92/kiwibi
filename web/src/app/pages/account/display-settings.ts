import { Component, inject } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { Contrast, TextSize, Theme, ThemeChoice } from '../../core/theme';
import { mark } from '../../core/translation';

/** Ce qui rend l'écran plus lisible. Gardé dans ce navigateur : un téléphone et un ordinateur se règlent chacun à part. */
@Component({
  selector: 'kiwibi-display-settings',
  imports: [TranslatePipe],
  template: `
    <section class="card" aria-labelledby="display-title">
      <div class="card-header kb-head"><h2 class="h3 mb-0" id="display-title">{{ 'Affichage' | translate }}</h2></div>
      <div class="card-body pt-0 d-grid gap-3">
        @for (setting of settings; track setting.name) {
          <div role="group" [attr.aria-label]="setting.name | translate">
            <div class="form-label" aria-hidden="true">{{ setting.name | translate }}</div>
            <div class="btn-group w-100">
              @for (option of setting.options; track option.value) {
                <button
                  type="button" class="btn btn-plain" [class.active]="setting.value() === option.value" [attr.aria-pressed]="setting.value() === option.value"
                  (click)="setting.choose(option.value)"
                >{{ option.name | translate }}</button>
              }
            </div>
          </div>
        }
        <p class="form-text mb-0">{{ 'Gardé sur cet appareil seulement : votre téléphone et votre ordinateur peuvent être réglés différemment.' | translate }}</p>
      </div>
    </section>
  `,
})
export class DisplaySettings {
  private readonly theme = inject(Theme);

  protected readonly settings: { name: string; value: () => string; choose: (value: string) => void; options: { value: string; name: string }[] }[] = [
    {
      name: mark('Taille du texte'), value: this.theme.size, choose: (value) => this.theme.resize(value as TextSize),
      options: [{ value: 'normal', name: mark('Normale') }, { value: 'large', name: mark('Grande') }, { value: 'huge', name: mark('Très grande') }],
    },
    {
      name: mark('Contraste'), value: this.theme.contrast, choose: (value) => this.theme.strengthen(value as Contrast),
      options: [{ value: 'normal', name: mark('Normal') }, { value: 'strong', name: mark('Fort') }],
    },
    {
      name: mark('Couleurs'), value: this.theme.choice, choose: (value) => this.theme.choose(value as ThemeChoice),
      options: [{ value: 'light', name: mark('Claires') }, { value: 'dark', name: mark('Sombres') }, { value: 'auto', name: mark("Comme l'appareil") }],
    },
  ];
}
