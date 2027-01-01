import { TranslatePipe } from '@ngx-translate/core';
import { Component, ElementRef, afterRenderEffect, input, output, viewChild } from '@angular/core';

/** Le cadre des fenêtres : titre, contenu, erreur, boutons. */
@Component({
  selector: 'kiwibi-dialog',
  imports: [TranslatePipe],
  template: `
    <form novalidate (submit)="$event.preventDefault(); save.emit()">
      <div class="modal-header">
        <h2 class="modal-title h3" id="dialog-title">{{ heading() }}</h2>
        <button type="button" class="btn-close" [attr.aria-label]="'Fermer' | translate" (click)="cancel.emit()"></button>
      </div>
      <div class="modal-body">
        <ng-content />
        @if (error(); as message) {
          <div #problem class="kb-alert mt-3" role="alert">
            <i class="bi bi-exclamation-triangle" aria-hidden="true"></i>{{ message }}
          </div>
        }
      </div>
      @if (!bare()) {
      <div class="modal-footer">
        @if (other(); as text) {
          <button type="button" class="btn btn-plain" (click)="previous.emit()">{{ text }}</button>
        } @else if (back()) {
          <button type="button" class="btn btn-plain me-auto" (click)="previous.emit()"><i class="bi bi-chevron-left me-1" aria-hidden="true"></i>{{ 'Retour' | translate }}</button>
        } @else if (!closeOnly()) {
          <button type="button" class="btn btn-plain" (click)="cancel.emit()">{{ 'Annuler' | translate }}</button>
        }
        <button type="submit" class="btn" [class]="danger() ? 'btn-danger' : 'btn-primary'" [disabled]="busy()">
          {{ label() ?? ('Enregistrer' | translate) }}
        </button>
      </div>
      }
    </form>
  `,
})
export class DialogFrame {
  readonly heading = input.required<string>();
  /** Sans texte : « Enregistrer ». */
  readonly label = input<string>();
  readonly error = input<string | null>(null);
  readonly busy = input(false);
  readonly danger = input(false);
  /** Une fenêtre à lire : un seul bouton. */
  readonly closeOnly = input(false);
  /** Sans boutons en bas : un choix touché suffit. */
  readonly bare = input(false);
  /** Une fenêtre en étapes : « Retour » à la place d'« Annuler ». */
  readonly back = input(false);
  /** Un second geste possible, à la place d'« Annuler » : « Ajouter le suivant ». Annoncé par « previous ». */
  readonly other = input<string>();
  readonly previous = output<void>();
  readonly save = output<void>();
  readonly cancel = output<void>();

  private readonly problem = viewChild<ElementRef<HTMLElement>>('problem');
  /** Dans une longue fenêtre, l'erreur est sous ce qui est affiché : elle vient en vue. */
  private readonly showProblem = afterRenderEffect(() => {
    if (this.error()) this.problem()?.nativeElement.scrollIntoView({ block: 'nearest' });
  });
}
