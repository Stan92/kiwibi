import { httpResource } from '@angular/common/http';
import { Component, computed, input, output, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { DeviceList } from '../core/models';

let next = 0;

/** Un bouton qui ouvre une recherche, pour ajouter à une liste un appareil qui mesure quelque chose. */
@Component({
  selector: 'kiwibi-device-add',
  imports: [TranslatePipe],
  template: `
    @if (searching()) {
      <label class="form-label mt-2" [for]="fieldId">{{ 'Ajouter un appareil' | translate }}</label>
      <input #words [id]="fieldId" type="search" class="form-control" autocomplete="off" [placeholder]="'Nom ou lieu' | translate" (input)="search.set(words.value)" />
      <div class="kb-chips mt-2">
        @for (one of found(); track one.id) {
          <button type="button" class="btn btn-plain text-break" (click)="choose(one)"><i class="bi bi-plus-lg me-1" aria-hidden="true"></i>{{ one.name }}</button>
        } @empty {
          @if (!list.isLoading()) { <span class="small text-secondary">{{ 'Aucun autre appareil qui mesure quelque chose.' | translate }}</span> }
        }
      </div>
    } @else {
      <button type="button" class="btn btn-plain w-100 mt-2" (click)="searching.set(true)"><i class="bi bi-plus-lg me-2" aria-hidden="true"></i>{{ label() }}</button>
    }
  `,
})
export class DeviceAdd {
  readonly label = input.required<string>();
  /** Ceux qui sont déjà dans la liste. */
  readonly taken = input.required<readonly string[]>();
  readonly add = output<{ id: string; name: string }>();

  protected readonly fieldId = `device-add-${next++}`;
  protected readonly searching = signal(false);
  protected readonly search = signal('');
  protected readonly list = httpResource<DeviceList>(() => (this.searching() ? { url: '/api/devices', params: { page: 1, search: this.search() } } : undefined));
  protected readonly found = computed(() =>
    (this.list.hasValue() ? this.list.value().page.items : []).filter((d) => d.latest.length && !this.taken().includes(d.id)));

  protected choose(device: { id: string; name: string }): void {
    this.add.emit({ id: device.id, name: device.name });
    this.searching.set(false);
    this.search.set('');
  }
}
