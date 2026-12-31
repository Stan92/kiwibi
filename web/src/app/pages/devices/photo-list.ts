import { HttpClient, httpResource } from '@angular/common/http';
import { Component, computed, effect, inject, input, linkedSignal, output } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Catalog } from '../../core/catalog';
import { personSignal, refuted, reportOf } from '../../core/events';
import { dateTime } from '../../core/format';
import { latest } from '../../core/latest';
import { Page, Photo } from '../../core/models';
import { refreshOnChange } from '../../core/refresh';
import { Session } from '../../core/session';
import { Dialogs } from '../../shared/dialogs';
import { Pager } from '../../shared/pager';
import { PhotoDialog } from './photo-dialog';
import { PhotoImage } from './photo-image';
import { TranslatePipe } from '@ngx-translate/core';
import { t } from '../../core/translation';

/** Les photos envoyées par un appareil. Rien n'est montré s'il n'en a envoyé aucune. */
@Component({
  selector: 'kiwibi-photos',
  imports: [Pager, PhotoImage, TranslatePipe],
  template: `
    @if (photos(); as page) {
      @if (page.total) {
        <section class="card" [attr.aria-label]="'Photos' | translate">
          <div class="card-header kb-head flex-wrap">
            <h2 class="h3 mb-0">{{ 'Photos' | translate }}</h2>
            @if (session.canManage() && session.member()) {
              <div class="d-flex flex-wrap gap-2">
                @if (chosen(); as ids) {
                  <button type="button" class="btn btn-plain" (click)="chosen.set(null)">{{ 'Annuler' | translate }}</button>
                  <button type="button" class="btn btn-danger" [disabled]="!ids.size" (click)="removeChosen(ids)">{{ 'Supprimer ({{count}})' | translate: { count: ids.size } }}</button>
                } @else {
                  <button type="button" class="btn btn-plain" (click)="chosen.set(none)">{{ 'Sélectionner' | translate }}</button>
                  <button type="button" class="btn btn-danger" (click)="removeAll(page.total)">{{ 'Tout supprimer' | translate }}</button>
                }
              </div>
            }
          </div>
          <div class="card-body pt-0 kb-photos">
            @for (photo of rows(); track photo.id) {
              <button
                type="button" [attr.aria-pressed]="chosen() && chosen()!.has(photo.id)"
                (click)="chosen() ? toggle(photo.id) : open(photo)"
              >
                <kiwibi-photo [photo]="photo.id" [description]="photo.name" />
                <strong>{{ photo.name }}</strong>
                <span class="small text-secondary">{{ photo.detail }}</span>
              </button>
            }
          </div>
          <kiwibi-pager [label]="'photos' | translate" [current]="page.number" [total]="page.total" [size]="page.size" (choose)="number.set($event)" />
        </section>
      }
    }
  `,
})
export class PhotoList {
  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);
  private readonly catalog = inject(Catalog);
  protected readonly session = inject(Session);

  readonly device = input.required<string>();
  /** Combien l'appareil a de photos : la page décide ainsi de leur donner une rubrique. */
  readonly total = output<number>();
  protected readonly number = linkedSignal({ source: this.device, computation: () => 1 });
  protected readonly none: ReadonlySet<string> = new Set();
  /** Les photos choisies, d'une page à l'autre ; null : un clic ouvre la photo au lieu de la choisir. */
  protected readonly chosen = linkedSignal<string, ReadonlySet<string> | null>({ source: this.device, computation: () => null });
  private readonly list = httpResource<Page<Photo>>(() => ({
    url: `/api/devices/${encodeURIComponent(this.device())}/photos`, params: { page: this.number() },
  }));
  protected readonly photos = latest(this.list, this.device);
  protected readonly rows = computed(() =>
    this.photos()!.items.map(({ id, signal, data, at }) => ({
      id, at, name: this.catalog.of(this.device()).name(signal ?? ''), detail: [dateTime(at), reportOf(data)].filter(Boolean).join(' · '),
      // Seule une détection de personne peut être démentie ; null : rien à en dire.
      refuted: signal === personSignal ? refuted(data) : null,
    })),
  );

  constructor() {
    effect(() => this.total.emit(this.photos()?.total ?? 0));
    refreshOnChange(() => this.list.reload());
  }

  protected async open({ id, at, name, detail, refuted }: { id: string; at: string; name: string; detail: string; refuted: boolean | null }): Promise<void> {
    const shown = await this.dialogs.open(PhotoDialog, { photo: id, name, detail, refuted, at, device: this.device() });
    if (shown.removal) await this.remove(t('Supprimer une photo'), t('« {{name}} », {{detail}}.', { name, detail }), [id]);
    else if (shown.done) this.list.reload();
  }

  protected toggle(id: string): void {
    this.chosen.update((ids) => {
      const next = new Set(ids);
      if (!next.delete(id)) next.add(id);
      return next;
    });
  }

  protected removeChosen(ids: ReadonlySet<string>): Promise<void> {
    return this.remove(t('Supprimer la sélection'), ids.size === 1 ? t('1 photo.') : t('{{count}} photos.', { count: ids.size }), [...ids]);
  }

  protected removeAll(total: number): Promise<void> {
    return this.remove(t('Supprimer toutes les photos'), total === 1 ? t("La seule photo de l'appareil.") : t("Les {{count}} photos de l'appareil, toutes pages comprises.", { count: total }));
  }

  /** Sans liste : toutes les photos de l'appareil. */
  private async remove(title: string, what: string, ids?: string[]): Promise<void> {
    const url = `/api/devices/${encodeURIComponent(this.device())}/photos`;
    const gone = await this.dialogs.confirm(
      title, t("{{what}} C'est définitif sur Kiwibi ; la carte garde les siennes.", { what }), t('Supprimer'),
      () => firstValueFrom(ids ? this.http.post(`${url}/delete`, { ids }) : this.http.delete(url)),
    );
    if (!gone) return;
    this.chosen.set(null);
    this.list.reload();
  }
}
