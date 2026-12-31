import { Trash } from '../../core/trash';
import { HttpClient } from '@angular/common/http';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Place, Position } from '../../core/models';
import { Park } from '../../core/park';
import { Session } from '../../core/session';
import { t } from '../../core/translation';
import { TranslatePipe } from '@ngx-translate/core';
import { Band } from '../../shared/band';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';
import { MenuAction, MoreMenu } from '../../shared/more-menu';
import { PlaceViews } from './place-views';
import { Pager } from '../../shared/pager';
import { PositionPicker } from '../../shared/position-picker';
import { Dialogs } from '../../shared/dialogs';

@Component({
  imports: [ReactiveFormsModule, DialogFrame, PositionPicker, TranslatePipe],
  template: `
    <kiwibi-dialog
      [heading]="place ? ('Modifier un lieu' | translate) : ('Ajouter un lieu' | translate)" [label]="place ? ('Enregistrer' | translate) : ('Ajouter' | translate)"
      [busy]="busy()" [error]="error()" (save)="save()" (cancel)="close()"
    >
      <label class="form-label" for="place-name">{{ 'Nom' | translate }}</label>
      <input id="place-name" class="form-control" [formControl]="name" maxlength="60" [placeholder]="'Maison, bureau, atelier…' | translate" />
      <kiwibi-position class="d-block mt-3" [(position)]="position" />
    </kiwibi-dialog>
  `,
})
export class PlaceDialog extends DialogBase implements OnInit {
  place: Place | null = null;

  private readonly http = inject(HttpClient);
  protected readonly name = inject(NonNullableFormBuilder).control('');
  protected readonly position = signal<Position | null>(null);

  ngOnInit(): void {
    this.name.setValue(this.place?.name ?? '');
    this.position.set(this.place?.position ?? null);
  }

  protected save(): Promise<void> {
    return this.run(() => {
      const body = { name: this.name.value, position: this.position() };
      return firstValueFrom(
        this.place ? this.http.put(`/api/places/${this.place.id}`, body) : this.http.post('/api/places', body),
      );
    });
  }
}

@Component({
  imports: [Band, MoreMenu, Pager, PlaceViews, RouterLink, TranslatePipe],
  template: `
    <kiwibi-band [heading]="'Lieux et carte' | translate" />
    <div class="kb-content">
      <div class="d-flex flex-wrap justify-content-between gap-3">
        <kiwibi-place-views />
        @if (session.isSuper()) {
          <button type="button" class="btn btn-primary" (click)="edit(null)">
            <i class="bi bi-plus-lg me-1" aria-hidden="true"></i>{{ 'Ajouter un lieu' | translate }}
          </button>
        }
      </div>
      @if (park.failed()) {
        <div class="kb-alert" role="alert">
          <i class="bi bi-exclamation-triangle" aria-hidden="true"></i>
          <span class="flex-grow-1">{{ "La liste n'a pas pu être lue." | translate }}</span>
          <button type="button" class="btn btn-plain" (click)="park.reload()">{{ 'Réessayer' | translate }}</button>
        </div>
      }
      <section class="card" [attr.aria-label]="'Liste des lieux' | translate">
        <ul class="kb-rows">
          @for (place of rows(); track place.id) {
            <li class="kb-openable">
              <span class="kb-kind other"><i class="bi bi-geo-alt" aria-hidden="true"></i></span>
              <div class="what">
                <a class="kb-open text-break" routerLink="/devices" [queryParams]="{ place: place.id }">{{ place.name }}</a>
                <div class="small text-secondary">
                  {{ place.devices === 0 ? ('Aucun appareil' | translate) : place.devices === 1 ? ('1 appareil' | translate) : ('{{count}} appareils' | translate: { count: place.devices }) }}
                  @if (place.offline) {
                    <span class="kb-state off ms-2">{{ '{{count}} hors ligne' | translate: { count: place.offline } }}</span>
                  }
                </div>
              </div>
              <kiwibi-more [label]="more(place.name)" [actions]="actionsFor(place)" />
            </li>
          } @empty {
            <li class="text-secondary">
              @if (park.places()) {
                @if (session.isSuper()) { {{ "Aucun lieu pour l'instant." | translate }} } @else { {{ "Aucun lieu ne vous est affecté pour l'instant." | translate }} }
              } @else if (!park.failed()) {
                {{ 'Chargement…' | translate }}
              }
            </li>
          }
        </ul>
      </section>
      @if (total() > size) {
        <div class="card">
          <kiwibi-pager [label]="'lieux' | translate" [current]="page()" [total]="total()" [size]="size" (choose)="choose($event)" />
        </div>
      }
    </div>
  `,
})
export class Places {
  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);
  private readonly trash = inject(Trash);
  protected readonly park = inject(Park);
  protected readonly session = inject(Session);

  protected readonly size = 12;
  protected readonly more = (name: string) => t('Autres actions pour {{name}}', { name });

  protected actionsFor(place: Place): MenuAction[] {
    const name = place.name;
    return [
      ...(this.session.canManage() ? [{ icon: 'bi-pencil', name: t('Modifier'), label: t('Modifier {{name}}', { name }), run: () => this.edit(place) }] : []),
      { icon: 'bi-map', name: t('Voir sur la carte'), label: t('Voir {{name}} sur la carte', { name }), link: '/map', params: { place: place.id } },
      { icon: 'bi-clock-history', name: t('Revoir un moment'), label: t('Revoir un moment, {{name}}', { name }), link: '/moments', params: { place: place.id } },
      ...(this.session.isSuper() ? [{ icon: 'bi-trash', name: t('Mettre à la corbeille'), label: t('Mettre {{name}} à la corbeille', { name }), danger: true, run: () => this.remove(place) }] : []),
    ];
  }
  private readonly wanted = signal(1);
  protected readonly total = computed(() => this.park.places()?.length ?? 0);
  /** Supprimer le dernier lieu d'une page ramène à la précédente. */
  protected readonly page = computed(() => Math.min(this.wanted(), Math.max(1, Math.ceil(this.total() / this.size))));
  protected readonly rows = computed(() =>
    (this.park.places() ?? []).slice((this.page() - 1) * this.size, this.page() * this.size),
  );

  protected choose(page: number): void {
    this.wanted.set(page);
  }

  protected async edit(place: Place | null): Promise<void> {
    if ((await this.dialogs.open(PlaceDialog, { place })).done) this.park.reload();
  }

  protected async remove(place: Place): Promise<void> {
    await this.trash.put({
      kind: 'place', id: place.id, name: place.name,
      heading: t('Mettre un lieu à la corbeille'),
      text: t('« {{name}} » disparaît de Kiwibi.', { name: place.name }),
      url: `/api/places/${place.id}`,
      after: () => this.park.reload(),
    });
  }
}
