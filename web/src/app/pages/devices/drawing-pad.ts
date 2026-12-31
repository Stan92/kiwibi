import { Component, computed, model, signal } from '@angular/core';
import { decode, encode, extend, isFull } from '../../core/drawing';
import { TranslatePipe } from '@ngx-translate/core';
import { mark } from '../../core/translation';

/** Les encres, dans l'ordre où les cartes les numérotent. Leurs couleurs sont dans les styles. */
const inks = [mark('Blanc'), mark('Bleu'), mark('Jaune'), mark('Vert'), mark('Rouge'), mark('Violet')];

/** Dessiner au doigt ou à la souris. « value » est le dessin tel qu'il sera envoyé ; vide, la feuille est blanche. */
@Component({
  selector: 'kiwibi-drawing-pad',
  imports: [TranslatePipe],
  template: `
    <svg
      #sheet class="kb-drawing" viewBox="0 0 255 255" role="img" [attr.aria-label]="'Zone de dessin' | translate"
      (pointerdown)="start($event, sheet)" (pointermove)="move($event, sheet)" (pointerup)="drawing = false" (pointercancel)="drawing = false"
    >
      @for (line of lines(); track $index) {
        <polyline [attr.class]="line.ink" [attr.points]="line.points" />
      }
    </svg>
    <div class="d-flex flex-wrap align-items-center justify-content-between gap-2 mt-2">
      <div class="d-flex gap-2" role="group" [attr.aria-label]="'Couleur' | translate">
        @for (name of inks; track name; let i = $index) {
          <button
            type="button" class="kb-ink" [class]="'ink-' + i" [title]="name | translate" [attr.aria-label]="name | translate" [attr.aria-pressed]="ink() === i"
            (click)="ink.set(i)"
          ></button>
        }
      </div>
      <div class="btn-group btn-group-sm">
        <button type="button" class="btn btn-plain" [disabled]="!value()" (click)="undo()">{{ 'Annuler le trait' | translate }}</button>
        <button type="button" class="btn btn-plain" [disabled]="!value()" (click)="value.set('')">{{ 'Effacer' | translate }}</button>
      </div>
    </div>
    @if (full()) {
      <p class="small text-secondary mt-2 mb-0" role="status">{{ 'Le dessin est plein : envoyez-le, ou annulez un trait.' | translate }}</p>
    }
  `,
})
export class DrawingPad {
  readonly value = model('');

  protected readonly inks = inks;
  protected readonly ink = signal(0);
  protected drawing = false;

  private readonly strokes = computed(() => decode(this.value()));
  protected readonly full = computed(() => isFull(this.strokes()));
  protected readonly lines = computed(() =>
    this.strokes().map((s) => ({
      ink: `ink-${s.ink}`,
      // Un seul point : répété, il devient un trait de longueur nulle, que le navigateur arrondit en pastille.
      points: (s.points.length > 1 ? s.points : [s.points[0], s.points[0]]).join(' '),
    })),
  );

  protected start(event: PointerEvent, sheet: Element): void {
    if (event.button || !event.isPrimary || this.full()) return;
    sheet.setPointerCapture(event.pointerId); // le trait continue même si le doigt sort de la feuille
    this.drawing = true;
    this.value.set(encode([...this.strokes(), { ink: this.ink(), points: [this.at(event, sheet)] }]));
  }

  protected move(event: PointerEvent, sheet: Element): void {
    if (this.drawing && event.isPrimary) this.value.set(encode(extend(this.strokes(), this.at(event, sheet))));
  }

  protected undo(): void {
    this.value.set(encode(this.strokes().slice(0, -1)));
  }

  private at(event: PointerEvent, sheet: Element): [number, number] {
    const box = sheet.getBoundingClientRect();
    const scale = (value: number) => Math.max(0, Math.min(255, Math.round(value * 255)));
    return [scale((event.clientX - box.left) / box.width), scale((event.clientY - box.top) / box.height)];
  }
}
