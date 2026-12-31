import { TranslatePipe } from '@ngx-translate/core';
import { Component, computed, input, output, signal } from '@angular/core';
import { AnnouncementView, announcementKinds } from '../core/announcements';

/** Le bandeau d'une annonce. Aussi l'aperçu de l'administration, avant de la publier. */
@Component({
  selector: 'kiwibi-announcement-banner',
  imports: [TranslatePipe],
  template: `
    @let a = announcement();
    <section class="kb-announcement" [class]="a.kind" [class.rounded]="framed()" [attr.aria-label]="'Annonce de l\\'équipe Kiwibi' | translate">
      <i class="bi" [class]="kind().icon" aria-hidden="true"></i>
      <div class="kb-announcement-text" aria-live="polite">
        <p [class.open]="open()"><span class="visually-hidden">{{ '{{name}} :' | translate: { name: kind().name | translate } }} </span>{{ a.text }}</p>
        @if (!open() && a.text.length > 90) {
          <button type="button" class="btn btn-link btn-sm p-0 d-md-none" (click)="open.set(true)">{{ 'Lire la suite' | translate }}</button>
        }
      </div>
      @if (a.canHide) {
        <button type="button" class="btn-close" [attr.aria-label]="'Masquer l\\'annonce' | translate" [title]="'Masquer' | translate" (click)="hide.emit()"></button>
      }
    </section>
  `,
})
export class AnnouncementBanner {
  readonly announcement = input.required<Pick<AnnouncementView, 'kind' | 'text' | 'canHide'>>();
  /** Posé sur un fond : coins arrondis, sans filet. */
  readonly framed = input(false);
  readonly hide = output<void>();

  protected readonly open = signal(false);
  protected readonly kind = computed(() => announcementKinds[this.announcement().kind]);
}
