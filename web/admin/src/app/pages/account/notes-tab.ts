import { HttpClient, httpResource } from '@angular/common/http';
import { Component, computed, inject, input, output, signal } from '@angular/core';
import { errorMessage } from '@kiwibi/core/errors';
import { dateTime, day } from '@kiwibi/core/format';
import { latest } from '@kiwibi/core/latest';
import { Page } from '@kiwibi/core/models';
import { Toasts } from '@kiwibi/core/toasts';
import { t } from '@kiwibi/core/translation';
import { Dialogs } from '@kiwibi/shared/dialogs';
import { Pager } from '@kiwibi/shared/pager';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { liveRequest } from '../../core/live';
import { NoteRow, noteKinds } from '../../core/models';
import { NoteDialog, NoteDraft } from './note-dialog';

/**
 * Les notes internes d'un compte : écrites par l'équipe, jamais vues du client. L'épinglée vient d'abord ; chacun
 * modifie les siennes, un super administrateur supprime n'importe laquelle.
 */
@Component({
  selector: 'kiwibi-notes-tab',
  imports: [Pager, TranslatePipe],
  template: `
    <section class="card" [attr.aria-label]="'Notes' | translate">
      <div class="card-body d-flex justify-content-end">
        <button type="button" class="btn btn-primary" (click)="add()"><i class="bi bi-plus-lg me-1" aria-hidden="true"></i>{{ 'Écrire une note' | translate }}</button>
      </div>

      @if (list(); as found) {
        @if (rows().length) {
          <ul class="list-unstyled mb-0 kb-notes">
            @for (n of rows(); track n.id) {
              <li class="kb-note" [class.pinned]="n.pinned" [class.done]="n.done">
                  <div class="kb-note-head">
                    <i class="bi" [class]="n.icon" aria-hidden="true"></i>
                    <strong>{{ n.kindName }}</strong>
                    @if (n.pinned) { <span class="kb-state">📌 {{ 'Épinglée' | translate }}</span> }
                    @if (n.remindOn) {
                      <span class="kb-state" [class.off]="!n.done">
                        @if (n.done) { {{ 'Fait' | translate }} } @else { {{ 'Rappel le {{date}}' | translate: { date: n.remind } }} }
                      </span>
                    }
                    <span class="small text-secondary ms-auto">{{ n.by }}</span>
                  </div>
                  <p class="kb-note-text mb-2">{{ n.text }}</p>
                  <div class="d-flex gap-2 flex-wrap">
                    @if (n.kind === 'todo') {
                      <button type="button" class="btn btn-sm btn-plain" [disabled]="busy()" (click)="mark(n, { done: !n.done })">
                        {{ n.done ? ('Pas encore fait' | translate) : ('Marquer comme fait' | translate) }}
                      </button>
                    }
                    <button type="button" class="btn btn-sm btn-plain" [disabled]="busy()" (click)="mark(n, { pinned: !n.pinned })">
                      {{ n.pinned ? ('Désépingler' | translate) : ('Épingler' | translate) }}
                    </button>
                    @if (n.mine) {
                      <button type="button" class="btn btn-sm btn-plain" [disabled]="busy()" (click)="edit(n)">{{ 'Modifier' | translate }}</button>
                    }
                    @if (n.canDelete) {
                      <button type="button" class="btn btn-sm btn-outline-danger" [disabled]="busy()" (click)="remove(n)">{{ 'Supprimer' | translate }}</button>
                    }
                  </div>
              </li>
            }
          </ul>
        } @else {
          <p class="card-body text-secondary mb-0">{{ 'Aucune note pour ce compte.' | translate }}</p>
        }
        <kiwibi-pager [label]="'notes' | translate" [current]="found.number" [total]="found.total" [size]="found.size" (choose)="page.set($event)" />
      } @else {
        <p class="card-body text-secondary mb-0">{{ 'Chargement…' | translate }}</p>
      }
    </section>

  `,
})
export class NotesTab {
  private readonly http = inject(HttpClient);
  private readonly toasts = inject(Toasts);
  private readonly dialogs = inject(Dialogs);

  readonly accountId = input.required<string>();
  /** Après chaque changement : la fiche relit sa note épinglée et ses chiffres sans attendre. */
  readonly changed = output<void>();
  protected readonly page = signal(1);
  protected readonly busy = signal(false);

  private readonly resource = httpResource<Page<NoteRow>>(liveRequest(() => ({
    url: `/api/accounts/${this.accountId()}/notes`, params: { page: this.page() },
  }), () => this.accountId()));
  protected readonly list = latest(this.resource, () => this.accountId());
  protected readonly rows = computed(() => (this.list()?.items ?? []).map((n) => {
    const kind = noteKinds.find((k) => k.code === n.kind) ?? noteKinds[2];
    return {
      ...n, icon: kind.icon, kindName: t(kind.name),
      remind: n.remindOn ? day(n.remindOn) : '',
      by: n.editedAt
        ? t('{{author}}, le {{date}} (modifiée le {{edited}})', { author: n.author, date: dateTime(n.createdAt), edited: dateTime(n.editedAt) })
        : t('{{author}}, le {{date}}', { author: n.author, date: dateTime(n.createdAt) }),
    };
  }));

  private body(d: NoteDraft) {
    return { kind: d.kind, text: d.text, remindOn: d.remindOn };
  }

  protected async add(): Promise<void> {
    await this.dialogs.open(NoteDialog, {
      heading: t('Écrire une note'), label: t('Ajouter la note'),
      action: (d) => this.call(() => this.http.post(`/api/accounts/${encodeURIComponent(this.accountId())}/notes`, { ...this.body(d), pinned: d.pinned }), t('Note ajoutée.'))
        .then(() => this.page.set(1)),
    });
  }

  protected async edit(n: NoteRow): Promise<void> {
    await this.dialogs.open(NoteDialog, {
      heading: t('Modifier la note'), label: t('Enregistrer'), adding: false,
      start: { kind: n.kind, text: n.text, remindOn: n.remindOn },
      action: (d) => this.call(() => this.http.put(`/api/notes/${n.id}`, this.body(d)), t('Note modifiée.')),
    });
  }

  protected mark(n: NoteRow, change: { pinned?: boolean; done?: boolean }): Promise<boolean> {
    return this.send(() => this.http.post(`/api/notes/${n.id}/mark`, change), null);
  }

  protected remove(n: NoteRow): Promise<boolean> {
    return this.dialogs.confirm(t('Supprimer la note'), t('Elle disparaît pour toute l\'équipe ; son texte reste au journal.'), t('Supprimer'),
      () => this.send(() => this.http.post(`/api/notes/${n.id}/delete`, {}), t('Note supprimée.')));
  }

  /** Pour une fenêtre : l'erreur reste affichée dans la fenêtre. */
  private async call(request: () => ReturnType<HttpClient['post']>, done: string): Promise<void> {
    try {
      await firstValueFrom(request());
      this.toasts.success(done);
    } finally {
      this.resource.reload();
      this.changed.emit();
    }
  }

  private async send(request: () => ReturnType<HttpClient['post']>, done: string | null): Promise<boolean> {
    if (this.busy()) return false;
    this.busy.set(true);
    try {
      await firstValueFrom(request());
      if (done) this.toasts.success(done);
      return true;
    } catch (error) {
      this.toasts.failure(errorMessage(error));
      return false;
    } finally {
      this.busy.set(false);
      this.resource.reload();
      this.changed.emit();
    }
  }
}
