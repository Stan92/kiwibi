import { Component, afterRenderEffect, input, output } from '@angular/core';

export interface Tab {
  code: string;
  name: string;
  icon: string;
  /** Un nombre à côté du nom (les photos d'un appareil) ; rien à zéro. */
  count?: number;
}

/**
 * Une barre d'onglets. Chaque onglet commande le panneau « panel-{code} », que la page affiche elle-même.
 * Sur téléphone, la barre défile de côté : l'onglet ouvert y reste en vue, sans faire bouger la page.
 */
@Component({
  selector: 'kiwibi-tab-bar',
  host: { class: 'kb-tabs', role: 'tablist', '[attr.aria-label]': 'label()' },
  template: `
    @for (item of tabs(); track item.code) {
      <button
        type="button" role="tab" [id]="'tab-' + item.code" [attr.aria-selected]="item.code === active()"
        [attr.aria-controls]="'panel-' + item.code" (click)="choose.emit(item.code)"
      >
        <i class="bi" [class]="item.icon" aria-hidden="true"></i>{{ item.name }}
        @if (item.count) {
          <span class="count">{{ item.count }}</span>
        }
      </button>
    }
  `,
})
export class TabBar {
  readonly tabs = input.required<readonly Tab[]>();
  readonly active = input.required<string>();
  readonly label = input.required<string>();
  readonly choose = output<string>();

  private readonly showActive = afterRenderEffect(() => {
    const button = document.getElementById(`tab-${this.active()}`);
    const bar = button?.parentElement;
    if (!button || !bar) return;
    const [shown, wanted] = [bar.getBoundingClientRect(), button.getBoundingClientRect()];
    if (wanted.left < shown.left) bar.scrollLeft -= shown.left - wanted.left;
    else if (wanted.right > shown.right) bar.scrollLeft += wanted.right - shown.right;
  });
}
