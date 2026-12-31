import { HttpClient } from '@angular/common/http';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { InvitationLink, Role, User } from '../../core/models';
import { Park } from '../../core/park';
import { Session } from '../../core/session';
import { CopyField } from '../../shared/copy-field';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';
import { locale } from '../../core/locale';
import { t } from '../../core/translation';
import { TranslatePipe } from '@ngx-translate/core';

/** Inviter quelqu'un, ou changer son rôle et ses lieux. Après un ajout, « invitation » contient son lien. */
@Component({
  imports: [ReactiveFormsModule, DialogFrame, TranslatePipe],
  template: `
    <kiwibi-dialog
      [heading]="user ? user.displayName : ('Ajouter un utilisateur' | translate)" [label]="user ? ('Enregistrer' | translate) : ('Ajouter' | translate)"
      [busy]="busy()" [error]="error()" (save)="save()" (cancel)="close()"
    >
      <div [formGroup]="form">
        @if (!user) {
          <label class="form-label" for="user-name">{{ 'Nom' | translate }}</label>
          <input id="user-name" class="form-control mb-3" formControlName="displayName" maxlength="60" autocomplete="off" />
          <label class="form-label" for="user-email">{{ 'Adresse e-mail' | translate }}</label>
          <input id="user-email" type="email" class="form-control mb-3" formControlName="email" autocomplete="off" />
        }
        @if (session.isSuper()) {
          <label class="form-label" for="user-role">{{ 'Rôle' | translate }}</label>
          <select id="user-role" class="form-select" formControlName="role" aria-describedby="role-help">
            <option value="user">{{ 'Utilisateur' | translate }}</option>
            <option value="administrator">{{ 'Administrateur' | translate }}</option>
          </select>
          <div id="role-help" class="form-text mb-3">{{ 'Un utilisateur consulte ses lieux. Un administrateur gère aussi leurs appareils et leurs utilisateurs.' | translate }}</div>
        }
      </div>
      <fieldset>
        <legend class="form-label fs-6 mb-2">{{ 'Lieux' | translate }}</legend>
        @for (place of park.places(); track place.id) {
          <div class="form-check">
            <input
              class="form-check-input" type="checkbox" [id]="'place-' + place.id"
              [checked]="chosen().includes(place.id)" (change)="toggle(place.id)"
            />
            <label class="form-check-label" [for]="'place-' + place.id">{{ place.name }}</label>
          </div>
        }
        @if (user?.hasOtherPlaces) {
          <div class="form-text">{{ 'Cet utilisateur a aussi accès à des lieux que vous ne gérez pas : ils ne changent pas.' | translate }}</div>
        }
      </fieldset>
    </kiwibi-dialog>
  `,
})
export class UserDialog extends DialogBase implements OnInit {
  user: User | null = null;
  invitation: InvitationLink | null = null;

  private readonly http = inject(HttpClient);
  protected readonly park = inject(Park);
  protected readonly session = inject(Session);
  protected readonly form = inject(NonNullableFormBuilder).group({
    displayName: '', email: '', role: 'user' as Role,
  });
  protected readonly chosen = signal<string[]>([]);

  ngOnInit(): void {
    if (!this.user) return;
    this.form.patchValue({ role: this.user.role });
    this.chosen.set(this.user.places);
  }

  protected toggle(id: string): void {
    this.chosen.update((all) => (all.includes(id) ? all.filter((p) => p !== id) : [...all, id]));
  }

  protected save(): Promise<void> {
    return this.run(async () => {
      const { role, ...person } = this.form.getRawValue();
      const places = this.chosen();
      if (this.user) {
        await firstValueFrom(this.http.put(`/api/users/${this.user.id}`, { role, places }));
      } else {
        this.invitation = await firstValueFrom(
          this.http.post<InvitationLink>('/api/users', { ...person, role, places }),
        );
      }
    });
  }
}

/** Le lien à transmettre à la personne invitée. */
@Component({
  imports: [DialogFrame, CopyField, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="heading()" [label]="'Fermer' | translate" [closeOnly]="true" (save)="close()" (cancel)="close()">
      @if (link) {
        <p>
          @if (invitation?.sent) {
            {{ "L'invitation est partie par e-mail. Si elle n'arrive pas, vous pouvez aussi transmettre ce lien." | translate }}
          } @else {
            {{ 'Envoyez ce lien à la personne invitée.' | translate }}
          }
          {{ "Elle y choisira son mot de passe. Il ne sert qu'une fois, jusqu'au {{until}}." | translate: { until } }}
        </p>
        <kiwibi-copy fieldId="invitation-link" [label]="'Lien' | translate" [value]="link" />
      } @else {
        <p class="mb-0">{{ "Cette personne faisait déjà partie du compte : les lieux choisis s'ajoutent aux siens. Elle se connecte comme d'habitude." | translate }}</p>
      }
    </kiwibi-dialog>
  `,
})
export class InvitationDialog extends DialogBase implements OnInit {
  protected readonly heading = computed(() => t("Lien d'invitation"));
  invitation: InvitationLink | null = null;
  protected link = '';
  protected until = '';

  ngOnInit(): void {
    if (!this.invitation?.token) return;
    this.link = `${location.origin}/invitation#${this.invitation.token}`;
    this.until = new Date(this.invitation.expiresAt!).toLocaleDateString(locale(), {
      weekday: 'long', day: 'numeric', month: 'long',
    });
  }
}
