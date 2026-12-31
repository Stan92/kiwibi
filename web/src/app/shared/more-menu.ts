import { Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { BsDropdownModule } from 'ngx-bootstrap/dropdown';

export interface MenuAction {
  icon: string;
  name: string;
  /** Pour un lecteur d'écran, avec le nom de ce qui est touché : « Modifier Salon ». */
  label?: string;
  run?: () => unknown;
  /** Une page à ouvrir, au lieu de « run ». */
  link?: string;
  params?: Record<string, string>;
  disabled?: boolean;
  /** Supprimer, mettre à la corbeille : en rouge, séparé du reste. À donner en dernier. */
  danger?: boolean;
}

/** Le bouton « … » : les gestes d'une ligne ou d'un réglage, au même endroit partout. Rien s'il n'y a rien à faire. */
@Component({
  selector: 'kiwibi-more',
  imports: [BsDropdownModule, RouterLink, TranslatePipe],
  template: `
    @if (actions().length) {
      <div dropdown container="body" placement="bottom right">
        <button dropdownToggle type="button" class="btn btn-icon kb-more" [title]="'Autres actions' | translate" [attr.aria-label]="label()">
          <i class="bi bi-three-dots-vertical" aria-hidden="true"></i>
        </button>
        <ul *dropdownMenu class="dropdown-menu dropdown-menu-end">
          @for (action of actions(); track action.name; let first = $first) {
            @if (action.danger && !first) { <li><hr class="dropdown-divider"></li> }
            <li>
              @if (action.link; as link) {
                <a class="dropdown-item" [routerLink]="link" [queryParams]="action.params" [attr.aria-label]="action.label"><i class="bi me-2" [class]="action.icon" aria-hidden="true"></i>{{ action.name }}</a>
              } @else {
                <button
                  type="button" class="dropdown-item" [class.text-danger]="action.danger" [disabled]="!!action.disabled" [attr.aria-label]="action.label"
                  (click)="action.run?.()"
                ><i class="bi me-2" [class]="action.icon" aria-hidden="true"></i>{{ action.name }}</button>
              }
            </li>
          }
        </ul>
      </div>
    }
  `,
})
export class MoreMenu {
  readonly label = input.required<string>();
  readonly actions = input.required<readonly MenuAction[]>();
}
