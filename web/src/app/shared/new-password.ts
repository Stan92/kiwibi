import { TranslatePipe } from '@ngx-translate/core';
import { Component, computed, input } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { startWith, switchMap } from 'rxjs';
import { PageError } from '../core/errors';
import { mark, t } from '../core/translation';

// La règle du serveur (PasswordRules.cs), pour guider la saisie. C'est lui qui décide.
const rules: { name: string; test: RegExp }[] = [
  { name: mark('10 caractères'), test: /^[^]{10,}$/ },
  { name: mark('une minuscule'), test: /[a-z]/ },
  { name: mark('une majuscule'), test: /[A-Z]/ },
  { name: mark('un chiffre'), test: /[0-9]/ },
  { name: mark('un caractère spécial'), test: /[^a-zA-Z0-9]/ },
];
const different = mark('Les deux mots de passe sont différents.');

export type NewPasswordForm = FormGroup<{ password: FormControl<string>; again: FormControl<string> }>;

export const newPasswordForm = (): NewPasswordForm =>
  new FormGroup({ password: new FormControl('', { nonNullable: true }), again: new FormControl('', { nonNullable: true }) });

/** Le mot de passe choisi. Refuse, en disant pourquoi, s'il ne suit pas la règle ou si les deux saisies diffèrent. */
export function chosenPassword(form: NewPasswordForm): string {
  const { password, again } = form.getRawValue();
  const missing = rules.filter((rule) => !rule.test.test(password)).map((rule) => t(rule.name));
  if (missing.length) throw new PageError(t('Il manque au mot de passe : {{missing}}.', { missing: missing.join(', ') }));
  if (password !== again) throw new PageError(t(different));
  return password;
}

/** Choisir un mot de passe : deux saisies, et la règle qui se coche au fur et à mesure. */
@Component({
  selector: 'kiwibi-new-password',
  imports: [TranslatePipe, ReactiveFormsModule],
  template: `
    <ng-container [formGroup]="form()">
      <label class="form-label" [for]="field()">{{ label() ?? ('Choisissez un mot de passe' | translate) }}</label>
      <input
        type="password" class="form-control" formControlName="password" autocomplete="new-password"
        [id]="field()" [attr.aria-describedby]="field() + '-rules'"
      />
      <div class="form-text mb-3" [id]="field() + '-rules'">
        {{ 'Au moins :' | translate }}
        <ul class="kb-rules">
          @for (rule of state(); track rule.name) {
            <li [class.met]="rule.met">
              <i class="bi" [class]="rule.met ? 'bi-check-circle-fill' : 'bi-circle'" aria-hidden="true"></i>
              {{ rule.name | translate }}<span class="visually-hidden">{{ rule.met ? (text.yes | translate) : (text.no | translate) }}</span>
            </li>
          }
        </ul>
      </div>
      <label class="form-label" [for]="field() + '-again'">{{ 'Confirmation' | translate }}</label>
      <input
        type="password" class="form-control" formControlName="again" autocomplete="new-password"
        [id]="field() + '-again'" [attr.aria-describedby]="field() + '-same'"
      />
      <div class="form-text mb-3" role="status" [id]="field() + '-same'">{{ mismatch() ? (different | translate) : (text.again | translate) }}</div>
    </ng-container>
  `,
})
export class NewPassword {
  readonly form = input.required<NewPasswordForm>();
  /** Sans texte : « Choisissez un mot de passe ». */
  readonly label = input<string>();
  /** L'identifiant du premier champ, si la page a déjà un champ « password ». */
  readonly field = input('password');

  protected readonly different = different;
  protected readonly text = { yes: mark(' : oui'), no: mark(' : non'), again: mark('Le même mot de passe, une seconde fois.') };
  private readonly typed = toSignal(
    toObservable(this.form).pipe(switchMap((form) => form.valueChanges.pipe(startWith(form.value)))), { initialValue: { password: '', again: '' } },
  );
  protected readonly state = computed(() => {
    const password = this.typed().password ?? '';
    return rules.map(({ name, test }) => ({ name, met: test.test(password) }));
  });
  /** Dit seulement quand la seconde saisie ne peut plus devenir la bonne. */
  protected readonly mismatch = computed(() => !(this.typed().password ?? '').startsWith(this.typed().again ?? ''));
}
