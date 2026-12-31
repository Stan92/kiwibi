import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, model, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { errorMessage } from '../../core/errors';
import { FoundStation, MAX_STATIONS, Station, decode, encode } from '../../core/stations';
import { TranslatePipe } from '@ngx-translate/core';
import { mark, t } from '../../core/translation';

/** Les genres proposés, et leur mot dans l'annuaire. */
const genres = [
  { code: '', name: mark('Tous les genres') }, { code: 'news', name: mark('Info') }, { code: 'pop', name: mark('Pop') },
  { code: 'rock', name: mark('Rock') }, { code: 'jazz', name: mark('Jazz') }, { code: 'classical', name: mark('Classique') },
  { code: 'rap', name: mark('Rap') }, { code: 'electro', name: mark('Électro') },
];

/** Les stations d'une carte : les ranger, en retirer, en ajouter depuis l'annuaire. */
@Component({
  selector: 'kiwibi-station-list',
  imports: [TranslatePipe],
  template: `
    <ol class="kb-stations">
      @for (station of stations(); track station.url; let i = $index) {
        <li>
          <span class="kb-shrink flex-grow-1 text-break">{{ station.name }}</span>
          <button type="button" class="btn btn-plain btn-icon" [disabled]="$first" [attr.aria-label]="labels.up(station.name)" [title]="'Monter' | translate" (click)="move(i, -1)"><i class="bi bi-arrow-up" aria-hidden="true"></i></button>
          <button type="button" class="btn btn-plain btn-icon" [disabled]="$last" [attr.aria-label]="labels.down(station.name)" [title]="'Descendre' | translate" (click)="move(i, 1)"><i class="bi bi-arrow-down" aria-hidden="true"></i></button>
          <button type="button" class="btn btn-danger btn-icon" [attr.aria-label]="labels.remove(station.name)" [title]="'Retirer' | translate" (click)="remove(i)"><i class="bi bi-trash" aria-hidden="true"></i></button>
        </li>
      } @empty {
        <li class="text-secondary">{{ "Aucune station : la carte reprendra celles d'origine." | translate }}</li>
      }
    </ol>
    <p class="small text-secondary">{{ "{{count}} sur {{max}} au plus. Un changement n'est pris par la carte qu'une fois enregistré." | translate: { count: stations().length, max } }}</p>

    <div class="d-grid gap-2">
      <label class="form-label mb-0" for="station-name">{{ 'Ajouter une station' | translate }}</label>
      <input #text id="station-name" type="search" class="form-control" maxlength="60" [placeholder]="'Nom de la station' | translate" (keydown.enter)="$event.preventDefault(); search(text.value, genre.value, french.checked)" />
      <select #genre class="form-select" [attr.aria-label]="'Genre' | translate" [disabled]="!!text.value">
        @for (g of genres; track g.code) {
          <option [value]="g.code">{{ g.name | translate }}</option>
        }
      </select>
      <div class="form-check form-switch kb-setting">
        <label class="form-check-label" for="station-french">{{ 'Stations françaises seulement' | translate }}</label>
        <input #french type="checkbox" role="switch" class="form-check-input" id="station-french" checked />
      </div>
      <button type="button" class="btn btn-plain" [disabled]="searching()" (click)="search(text.value, genre.value, french.checked)">{{ 'Chercher' | translate }}</button>
    </div>
    @if (problem(); as message) {
      <p class="kb-alert mt-2 mb-0" role="alert">{{ message }}</p>
    }
    @if (found(); as list) {
      <ul class="kb-stations found mt-2">
        @for (station of list; track station.url) {
          <li>
            <span class="kb-shrink flex-grow-1 text-break">
              {{ station.name }}
              <span class="small text-secondary d-block">{{ station.codec }}{{ station.bitrate ? ' · ' + station.bitrate + ' kb/s' : '' }}</span>
            </span>
            <button type="button" class="btn btn-plain" [disabled]="full() || has(station)" [attr.aria-label]="labels.add(station.name)" (click)="add(station)">@if (has(station)) { {{ 'Ajoutée' | translate }} } @else { {{ 'Ajouter' | translate }} }</button>
          </li>
        } @empty {
          <li class="text-secondary">{{ 'Aucune station trouvée.' | translate }}</li>
        }
      </ul>
    }
  `,
})
export class StationList {
  readonly value = model('');

  private readonly http = inject(HttpClient);
  protected readonly genres = genres;
  protected readonly labels = {
    up: (name: string) => t('Monter {{name}}', { name }),
    down: (name: string) => t('Descendre {{name}}', { name }),
    remove: (name: string) => t('Retirer {{name}}', { name }),
    add: (name: string) => t('Ajouter {{name}}', { name }),
  };
  protected readonly max = MAX_STATIONS;
  protected readonly stations = computed(() => decode(this.value()));
  protected readonly full = computed(() => this.stations().length >= MAX_STATIONS);
  protected readonly found = signal<FoundStation[] | null>(null);
  protected readonly searching = signal(false);
  protected readonly problem = signal<string | null>(null);

  protected has(station: Station): boolean {
    return this.stations().some((s) => s.url === station.url);
  }

  protected add(station: Station): void {
    this.value.set(encode([...this.stations(), station]));
  }

  protected remove(index: number): void {
    this.value.set(encode(this.stations().filter((_, i) => i !== index)));
  }

  protected move(index: number, step: number): void {
    const list = [...this.stations()];
    const [station] = list.splice(index, 1);
    list.splice(index + step, 0, station);
    this.value.set(encode(list));
  }

  protected async search(name: string, genre: string, french: boolean): Promise<void> {
    this.searching.set(true);
    this.problem.set(null);
    try {
      const params = { name: name.trim(), genre, french };
      this.found.set(await firstValueFrom(this.http.get<FoundStation[]>('/api/radio/stations', { params })));
    } catch (error) {
      this.found.set(null);
      this.problem.set(errorMessage(error));
    } finally {
      this.searching.set(false);
    }
  }
}
