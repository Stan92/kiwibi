import { HttpClient } from '@angular/common/http';
import { Component, ElementRef, HostListener, computed, effect, inject, signal, untracked, viewChild } from '@angular/core';
import { Router } from '@angular/router';
import { t } from '../../core/translation';
import { TranslatePipe } from '@ngx-translate/core';
import { SEARCH_SOURCE, Search, SearchEntry, grouped, keepRecent, matches, minLength, readRecent } from './search';

/** Une touche tapée dans un champ ne doit pas ouvrir la recherche. */
const typing = (target: EventTarget | null): boolean =>
  target instanceof HTMLElement && (target.isContentEditable || /^(input|textarea|select)$/i.test(target.tagName));

/**
 * La recherche globale : `Ctrl+K` (`⌘K`), `/` ou la loupe de la barre du haut. Pages et actions sont cherchées
 * dans le navigateur, le reste par le serveur 250 ms après la dernière touche. En plein écran sur téléphone.
 */
@Component({
  selector: 'kiwibi-search-panel',
  imports: [TranslatePipe],
  template: `
    @if (search.opened()) {
      <div class="kb-search-backdrop" (click)="search.close()"></div>
      <div class="kb-search" role="dialog" aria-modal="true" [attr.aria-label]="'Rechercher' | translate">
        <div class="kb-search-field">
          <i class="bi bi-search" aria-hidden="true"></i>
          <input
            #field type="search" class="form-control" role="combobox" aria-autocomplete="list" aria-controls="search-results"
            [attr.aria-expanded]="flat().length > 0" [attr.aria-activedescendant]="active() >= 0 ? 'search-' + active() : null"
            [attr.aria-label]="'Rechercher' | translate" [placeholder]="'Rechercher une page, un appareil, un lieu…' | translate"
            autocomplete="off" [value]="query()" (input)="type($any($event.target).value)" (keydown)="key($event)"
          />
          <button type="button" class="btn btn-plain" (click)="search.close()">{{ 'Fermer' | translate }}</button>
        </div>
        <div class="kb-search-results" id="search-results" role="listbox" [attr.aria-label]="'Résultats' | translate">
          @for (g of groups(); track g.group) {
            <div role="group" [attr.aria-labelledby]="'search-group-' + $index">
              <div class="kb-search-group" [id]="'search-group-' + $index" role="presentation">{{ g.group }}</div>
              @for (e of g.entries; track e.key) {
                <div
                  class="kb-search-option" role="option" [id]="'search-' + indexOf(e)" [attr.aria-selected]="indexOf(e) === active()"
                  [attr.aria-disabled]="inert(e) ? true : null" [class.kb-search-info]="inert(e)"
                  [class.active]="indexOf(e) === active()" (mousemove)="active.set(indexOf(e))" (click)="choose(e)"
                >
                  <i class="bi" [class]="e.icon" aria-hidden="true"></i>
                  <span class="flex-grow-1 text-break">
                    <span class="d-block">{{ e.name }}</span>
                    @if (e.detail) { <span class="d-block small text-secondary">{{ e.detail }}</span> }
                  </span>
                </div>
              }
            </div>
          }
          @if (!flat().length) {
            <p class="text-secondary mb-0 p-3" role="status">
              @if (query().trim().length === 0) {
                {{ 'Tapez quelques lettres. Ctrl+K ou / ouvrent la recherche depuis toutes les pages.' | translate }}
              } @else if (loading()) {
                {{ 'Recherche…' | translate }}
              } @else {
                {{ 'Rien trouvé.' | translate }}
              }
            </p>
          }
        </div>
      </div>
    }
  `,
})
export class SearchPanel {
  protected readonly search = inject(Search);
  private readonly source = inject(SEARCH_SOURCE);
  private readonly router = inject(Router);
  private readonly http = inject(HttpClient);
  private readonly field = viewChild<ElementRef<HTMLInputElement>>('field');

  protected readonly query = signal('');
  protected readonly active = signal(-1);
  protected readonly loading = signal(false);
  private readonly found = signal<SearchEntry[]>([]);
  private timer: ReturnType<typeof setTimeout> | undefined;
  /** Une réponse arrivée après une autre frappe est ignorée. */
  private asked = 0;

  protected readonly groups = computed(() => {
    const q = this.query().trim();
    if (!q) {
      const recent = readRecent(this.source.owner());
      return recent.length ? [{ group: t('Récemment ouverts'), entries: recent }] : [];
    }
    return grouped([...this.source.local().filter((e) => matches(e, q)), ...this.found()]);
  });
  protected readonly flat = computed(() => this.groups().flatMap((g) => g.entries));

  constructor() {
    effect(() => {
      if (!this.search.opened()) return;
      untracked(() => {
        this.query.set('');
        this.found.set([]);
        this.active.set(-1);
      });
      // Le champ n'existe qu'après le rendu.
      queueMicrotask(() => this.field()?.nativeElement.focus());
    });
  }

  protected indexOf(entry: SearchEntry): number {
    return this.flat().indexOf(entry);
  }

  protected type(value: string): void {
    this.query.set(value);
    this.active.set(value.trim() ? 0 : -1);
    clearTimeout(this.timer);
    this.found.set([]);
    const url = value.trim().length >= minLength ? this.source.remote?.(value.trim()) : null;
    if (!url) {
      this.loading.set(false);
      return;
    }
    this.loading.set(true);
    const asked = ++this.asked;
    this.timer = setTimeout(() => {
      this.http.get<SearchEntry[]>(url).subscribe({
        next: (entries) => {
          if (asked === this.asked) this.found.set(entries);
        },
        complete: () => asked === this.asked && this.loading.set(false),
        error: () => asked === this.asked && this.loading.set(false),
      });
    }, 250);
  }

  protected key(event: KeyboardEvent): void {
    const count = this.flat().length;
    if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      event.preventDefault();
      if (!count) return;
      const step = event.key === 'ArrowDown' ? 1 : -1;
      this.active.set((this.active() + step + count) % count);
    } else if (event.key === 'Enter') {
      event.preventDefault();
      const entry = this.flat()[Math.max(this.active(), 0)];
      if (entry) this.choose(entry);
    }
  }

  /** Un résultat sans lien ni action ne fait que renseigner. */
  protected inert(entry: Partial<SearchEntry>): boolean {
    return !entry.link && !entry.run;
  }

  protected choose(entry: SearchEntry): void {
    if (this.inert(entry)) return;
    this.search.close();
    if (entry.run) {
      entry.run();
      return;
    }
    keepRecent(this.source.owner(), entry);
    if (!entry.key.startsWith('page:')) this.source.opened?.(entry, this.query().trim());
    void this.router.navigate([entry.link], { queryParams: entry.query ?? {} });
  }

  @HostListener('document:keydown', ['$event'])
  protected shortcut(event: KeyboardEvent): void {
    if (this.search.opened()) {
      if (event.key === 'Escape') {
        event.preventDefault();
        this.search.close();
      }
      return;
    }
    const command = (event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'k';
    if (command || (event.key === '/' && !typing(event.target) && !event.ctrlKey && !event.metaKey && !event.altKey)) {
      event.preventDefault();
      this.search.open();
    }
  }
}
