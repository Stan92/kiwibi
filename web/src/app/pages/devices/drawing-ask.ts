import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, inject, input, output, signal, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Assistant } from '../../core/assistant';
import { errorMessage } from '../../core/errors';
import { Dictate } from '../../shared/dictate';
import { TranslatePipe } from '@ngx-translate/core';

/** « caption » : la légende, si la personne en a demandé une. */
export interface DrawingDraft {
  drawing: string;
  caption: string | null;
}

/** Décrire un dessin, pour qu'une IA le compose ou retouche celui de la feuille. Absent si le compte n'a pas de clé d'IA. */
@Component({
  selector: 'kiwibi-drawing-ask',
  imports: [Dictate, TranslatePipe],
  template: `
    @if (assistant.available()) {
      <label class="form-label" for="drawing-ask">@if (drawing()) { {{ 'Décrire une retouche' | translate }} } @else { {{ 'Décrire un dessin' | translate }} }</label>
      <div class="kb-ask mb-2">
        <input
          #field id="drawing-ask" class="form-control" maxlength="500"
          [placeholder]="drawing() ? ('Ajoute deux étoiles' | translate) : ('Un chat endormi sur un livre' | translate)" (keydown.enter)="$event.preventDefault(); ask(field)"
        />
        <kiwibi-dictate [field]="field" [assistant]="assistant" [disabled]="busy()" />
        <button type="button" class="btn btn-plain" [disabled]="busy()" (click)="ask(field)">
          @if (busy()) {
            <span class="spinner-border spinner-border-sm me-2" aria-hidden="true"></span>
          }
          @if (drawing()) { {{ 'Retoucher' | translate }} } @else { {{ 'Dessiner' | translate }} }
        </button>
      </div>
      @if (error(); as message) {
        <p class="kb-alert mb-2" role="alert">{{ message }}</p>
      }
      @if (before() !== null && !busy()) {
        <button type="button" class="btn btn-link btn-sm p-0 mb-2" (click)="back()">{{ "Revenir au dessin d'avant" | translate }}</button>
      }
    }
  `,
})
export class DrawingAsk {
  readonly device = input.required<string>();
  /** Le dessin de la feuille ; vide, elle est blanche. */
  readonly drawing = input.required<string>();
  readonly made = output<DrawingDraft>();

  private readonly http = inject(HttpClient);
  private readonly destroyed = inject(DestroyRef);
  protected readonly assistant = inject(Assistant);
  private readonly dictate = viewChild(Dictate);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  /** Ce que la dernière proposition a remplacé, s'il y avait quelque chose. */
  protected readonly before = signal<string | null>(null);

  protected ask(field: HTMLInputElement): void {
    const description = field.value.trim();
    if (!description || this.busy()) return;
    this.dictate()?.cancel();
    this.busy.set(true);
    this.error.set(null);
    this.http.post<DrawingDraft>(`/api/devices/${encodeURIComponent(this.device())}/drawing-drafts`, { description, previous: this.drawing() || null })
      .pipe(takeUntilDestroyed(this.destroyed))
      .subscribe({
        next: (draft) => {
          this.before.set(this.drawing() || null);
          this.made.emit(draft);
          field.value = '';
          this.busy.set(false);
        },
        error: (error) => {
          this.error.set(errorMessage(error));
          this.busy.set(false);
        },
      });
  }

  protected back(): void {
    this.made.emit({ drawing: this.before()!, caption: null });
    this.before.set(null);
  }
}
