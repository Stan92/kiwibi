import { Component, ElementRef, computed, model, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TranslatePipe } from '@ngx-translate/core';
import { roomIcons } from '../../core/rooms';
import { t } from '../../core/translation';
import { iconFor } from './room-icon';

/** Le nom d'une pièce et son icône, sur une ligne. L'icône suit le nom ; choisie sans nom, elle propose le sien. */
@Component({
  selector: 'kiwibi-room-name',
  imports: [FormsModule, TranslatePipe],
  template: `
    <label class="form-label" for="room-name">{{ 'Nom de la pièce' | translate }}</label>
    <div class="d-flex gap-2">
      <input id="room-name" class="form-control" [ngModel]="name()" (ngModelChange)="name.set($event)" [ngModelOptions]="{ standalone: true }" maxlength="60" autocomplete="off" />
      <button
        #button type="button" class="btn btn-plain kb-icon-pick" popovertarget="room-icons" [attr.aria-label]="'Icône : {{name}}' | translate: { name: shown().name }" [title]="'Icône' | translate"
      ><i class="bi" [class]="shown().icon" aria-hidden="true"></i><i class="bi bi-chevron-down" aria-hidden="true"></i></button>
      <ng-content />
    </div>
    <div #menu id="room-icons" class="kb-icon-menu" popover role="group" [attr.aria-label]="'Icône' | translate" (beforetoggle)="place($event)">
      @for (one of icons(); track one.code) {
        <button
          type="button" class="btn btn-plain btn-icon" [class.active]="shown().code === one.code" [attr.aria-pressed]="shown().code === one.code"
          [title]="one.name" [attr.aria-label]="one.name" (click)="choose(one)"
        ><i class="bi" [class]="one.icon" aria-hidden="true"></i></button>
      }
    </div>
  `,
  host: { '(keydown.escape)': 'escape($event)' },
})
export class RoomName {
  readonly name = model.required<string>();
  /** Null : celle du nom. */
  readonly icon = model.required<string | null>();

  private readonly button = viewChild.required<ElementRef<HTMLElement>>('button');
  private readonly menu = viewChild.required<ElementRef<HTMLElement>>('menu');
  protected readonly opened = signal(false);
  /** Le nom écrit par une icône : une autre icône peut le remplacer, jamais un nom tapé. */
  private given = '';

  protected readonly icons = computed(() => Object.entries(roomIcons).map(([code, one]) => ({ code, icon: one.icon, name: t(one.name) })));
  protected readonly shown = computed(() => {
    const code = this.icon() ?? iconFor(this.name());
    return this.icons().find((one) => one.code === code) ?? this.icons().at(-1)!;
  });

  protected choose(one: { code: string; name: string }): void {
    if (!this.name().trim() || this.name() === this.given) {
      this.given = one.code === 'other' ? '' : one.name;
      this.name.set(this.given);
    }
    this.icon.set(one.code);
    this.hide();
  }

  /** Échap ferme la grille, pas la fenêtre. */
  protected escape(event: Event): void {
    if (!this.opened()) return;
    event.stopPropagation();
    this.hide();
  }

  private hide(): void {
    this.menu().nativeElement.hidePopover();
    this.button().nativeElement.focus();
  }

  /** Au-dessus du bouton, ou dessous s'il est trop haut, sans sortir de l'écran. */
  protected place(event: Event): void {
    this.opened.set((event as ToggleEvent).newState === 'open');
    if (!this.opened()) return;
    const [at, style] = [this.button().nativeElement.getBoundingClientRect(), this.menu().nativeElement.style];
    const [width, height, gap] = [318, 170, 6];
    style.left = `${Math.max(8, Math.min(at.right, innerWidth - 8) - width)}px`;
    [style.top, style.bottom] = at.top > height ? ['auto', `${innerHeight - at.top + gap}px`] : [`${at.bottom + gap}px`, 'auto'];
  }
}
