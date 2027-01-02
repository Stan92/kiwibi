import { HttpClient } from '@angular/common/http';
import { Component, ElementRef, OnInit, afterRenderEffect, computed, inject, signal, viewChild } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { errorMessage } from '../../core/errors';
import { localPages } from '../../core/local-pages';
import { Park } from '../../core/park';
import { Reading, SensorValues, readingShort } from '../../core/sensors';
import { t } from '../../core/translation';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';
import { Pager } from '../../shared/pager';
import { AutoModel } from './auto-model';
import { SenseList, SenseRow, SenseValue, senseRows } from './sense-list';

interface GroupValues {
  values: SenseValue[];
  model: string | null;
  like: string | null;
  autoId: string | null;
  auto: boolean;
  measures: SensorValues['measures'];
  states: SensorValues['states'];
}

interface GroupPreview {
  problem: string | null;
  sensors: { id: string; name: string; placeId: string; items: Reading[]; odd: string | null; note: string | null }[];
}

interface Line {
  id: string;
  name: string;
  placeId: string;
  text: string;
  odd: string | null;
  note: string | null;
  on: boolean;
}

interface Outcome {
  done: number;
  failed: { name: string; why: string }[];
}

/** Dire une seule fois ce que veulent dire les valeurs de plusieurs capteurs : leurs valeurs, puis la liste à vérifier. */
@Component({
  imports: [AutoModel, DialogFrame, Pager, RouterLink, SenseList, TranslatePipe],
  template: `
    <kiwibi-dialog
      [heading]="heading()" [label]="main()" [busy]="busy()" [error]="error()" [back]="step() === 'check'" [closeOnly]="step() === 'done' || !values()"
      (previous)="step.set('values')" (save)="next()" (cancel)="close()"
    >
      <div #top></div>
      @switch (step()) {
        @case ('values') {
          @if (values(); as v) {
            <p class="small text-secondary mb-1">{{ 'Étape {{step}} sur {{total}}' | translate: { step: 1, total: 2 } }}</p>
            <p>
              @if (v.like) { {{ 'Le même modèle que « {{name}} » : voici ses réglages. Vérifiez, puis continuez.' | translate: { name: v.like } }} }
              @else { {{ "Dites ce que veut dire chaque valeur. Kiwibi a rempli ce qu'il a reconnu. Des capteurs différents servent d'exemple." | translate }} }
            </p>
            <kiwibi-senses [(rows)]="rows" [measures]="v.measures" [states]="v.states" />
            <div class="mt-3">
              <label class="form-label" for="group-model">{{ 'Nom de ce modèle (facultatif)' | translate }}</label>
              <input id="group-model" class="form-control" maxlength="60" [value]="model()" (input)="model.set($any($event.target).value)" />
              <p class="form-text mb-0">{{ 'Au prochain capteur identique, ces réglages seront proposés tout de suite.' | translate }}</p>
            </div>
          } @else if (!error()) { <p class="text-secondary mb-0">{{ 'Chargement…' | translate }}</p> }
        }
        @case ('check') {
          <p class="small text-secondary mb-1">{{ 'Étape {{step}} sur {{total}}' | translate: { step: 2, total: 2 } }}</p>
          <p>{{ "Voici ce que Kiwibi lit. Regardez si c'est plausible. Un capteur décoché reste à qualifier." | translate }}</p>
          @if (lines().length > 10) {
            <input type="search" class="form-control mb-3" [attr.aria-label]="'Chercher un capteur' | translate" [placeholder]="'Chercher un capteur' | translate" [value]="find()" (input)="find.set($any($event.target).value)" />
          }
          <label class="form-check mb-2">
            <input type="checkbox" class="form-check-input" [checked]="chosen().length === lines().length" [indeterminate]="chosen().length > 0 && chosen().length < lines().length" (change)="all($any($event.target).checked)" />
            <span class="form-check-label" role="status">{{ counted() }}</span>
          </label>
          <ul class="list-unstyled kb-batch mb-0">
            @for (line of pages.rows(); track line.id) {
              <li [class.kb-odd]="line.odd">
                <label class="form-check mb-0">
                  <input type="checkbox" class="form-check-input" [checked]="line.on" (change)="change(line, { on: $any($event.target).checked })" />
                  <span class="form-check-label">
                    <strong class="d-block text-break">{{ line.name }}</strong>
                    @if (line.text) { <span class="d-block">{{ line.text }}</span> }
                    @if (line.odd) { <span class="d-block small kb-sense-doubt"><i class="bi bi-exclamation-triangle me-1" aria-hidden="true"></i>{{ line.odd }}</span> }
                    @if (line.note) { <span class="d-block small text-secondary">{{ line.note }}</span> }
                  </span>
                </label>
                <button type="button" class="btn btn-plain btn-sm" [attr.aria-expanded]="open() === line.id" [attr.aria-label]="editLabel(line)" (click)="open.set(open() === line.id ? null : line.id)">
                  <i class="bi bi-pencil" aria-hidden="true"></i>
                </button>
                @if (open() === line.id) {
                  <div class="kb-sense-words">
                    <label><span>{{ 'Son nom' | translate }}</span><input class="form-control" maxlength="60" [value]="line.name" (change)="rename(line, $any($event.target))" /></label>
                    <label>
                      <span>{{ 'Son lieu' | translate }}</span>
                      <select class="form-select" (change)="change(line, { placeId: $any($event.target).value })">
                        @for (place of park.places(); track place.id) { <option [value]="place.id" [selected]="place.id === line.placeId">{{ place.name }}</option> }
                      </select>
                    </label>
                  </div>
                }
              </li>
            } @empty { <li class="text-secondary">{{ 'Aucun capteur à ce nom.' | translate }}</li> }
          </ul>
          @if (pages.total() > pages.size) {
            <kiwibi-pager [label]="'capteurs' | translate" [current]="pages.page()" [total]="pages.total()" [size]="pages.size" (choose)="pages.choose($event); open.set(null)" />
          }
        }
        @case ('done') {
          <div class="kb-verdict ok mb-3" role="status">
            <i class="bi bi-check-circle-fill kb-mark ok" aria-hidden="true"></i>
            <span><strong>{{ ready() }}</strong>{{ 'Leurs messages encore gardés arrivent sur leurs courbes.' | translate }}</span>
          </div>
          @if (outcome()!.failed.length) {
            <div class="kb-alert mb-3" role="alert">
              <i class="bi bi-exclamation-triangle" aria-hidden="true"></i>
              <ul class="list-unstyled mb-0">@for (one of outcome()!.failed.slice(0, 10); track $index) { <li>{{ one.name }} : {{ one.why }}</li> }</ul>
            </div>
          }
          @if (left()) { <p>{{ left() }}</p> }
          @if (values()!.autoId && announced) {
            <kiwibi-auto-model class="d-block mb-3" [relayId]="values()!.autoId!" [model]="announced" [(auto)]="auto" />
          }
          <h3 class="h5">{{ 'Et maintenant ?' | translate }}</h3>
          <ul class="list-unstyled mb-0 d-grid gap-2">
            <li><a routerLink="/devices" [queryParams]="{ tab: 'rooms' }" (click)="close()"><i class="bi bi-house-gear me-2" aria-hidden="true"></i>{{ 'Les ranger dans leurs pièces' | translate }}</a></li>
            <li><a routerLink="/alerts" (click)="close()"><i class="bi bi-bell me-2" aria-hidden="true"></i>{{ "Être prévenu si l'un d'eux se tait" | translate }}</a></li>
          </ul>
        }
      }
    </kiwibi-dialog>
  `,
})
export class GroupDialog extends DialogBase implements OnInit {
  ids: string[] = [];
  /** Le modèle que leur serveur annonce. */
  announced: string | null = null;

  private readonly http = inject(HttpClient);
  protected readonly park = inject(Park);
  protected readonly step = signal<'values' | 'check' | 'done'>('values');
  protected readonly values = signal<GroupValues | null>(null);
  protected readonly rows = signal<SenseRow[]>([]);
  protected readonly model = signal('');
  protected readonly lines = signal<Line[]>([]);
  protected readonly find = signal('');
  protected readonly open = signal<string | null>(null);
  protected readonly outcome = signal<Outcome | null>(null);
  protected readonly auto = signal(false);

  private readonly top = viewChild<ElementRef<HTMLElement>>('top');
  private readonly fromTop = afterRenderEffect(() => {
    this.step();
    this.top()?.nativeElement.scrollIntoView({ block: 'end' });
  });

  protected readonly chosen = computed(() => this.lines().filter((l) => l.on));
  protected readonly pages = localPages(() => {
    const wanted = this.find().trim().toLocaleLowerCase();
    return this.lines().filter((l) => l.name.toLocaleLowerCase().includes(wanted));
  });
  protected readonly heading = computed(() => this.step() === 'done' ? t("C'est prêt") : t('Qualifier {{count}} capteurs', { count: this.ids.length }));
  protected readonly counted = computed(() => {
    const [count, total] = [this.chosen().length, this.lines().length];
    return count === 1 ? t('1 capteur choisi sur {{total}}', { total }) : t('{{count}} capteurs choisis sur {{total}}', { count, total });
  });
  protected readonly main = computed(() => {
    if (this.step() === 'done') return t('Terminé');
    if (!this.values()) return t('Fermer');
    if (this.step() === 'values') return t('Continuer');
    const count = this.chosen().length;
    return count === 1 ? t('Enregistrer 1 capteur') : t('Enregistrer {{count}} capteurs', { count });
  });
  protected readonly ready = computed(() => {
    const count = this.outcome()!.done;
    return count === 1 ? t('1 capteur est prêt.') : t('{{count}} capteurs sont prêts.', { count });
  });
  protected readonly left = computed(() => {
    const count = this.ids.length - this.outcome()!.done;
    return count <= 0 ? null : count === 1 ? t('Il en reste 1 à qualifier.') : t('Il en reste {{count}} à qualifier.', { count });
  });

  async ngOnInit(): Promise<void> {
    try {
      const values = await firstValueFrom(this.http.post<GroupValues>('/api/sensors/groups/values', { ids: this.ids }));
      this.values.set(values);
      this.auto.set(values.auto);
      this.model.set(values.model ?? '');
      this.rows.set(senseRows(values.values));
    } catch (error) {
      this.error.set(errorMessage(error));
    }
  }

  protected editLabel(line: Line): string {
    return t('Modifier {{name}}', { name: line.name });
  }

  protected change(line: Line, change: Partial<Line>): void {
    this.lines.update((lines) => lines.map((l) => (l.id === line.id ? { ...l, ...change } : l)));
  }

  protected rename(line: Line, field: HTMLInputElement): void {
    // Vidé : il garde son nom.
    field.value = field.value.trim() || line.name;
    this.change(line, { name: field.value });
  }

  protected all(on: boolean): void {
    this.lines.update((lines) => lines.map((l) => ({ ...l, on })));
  }

  protected async next(): Promise<void> {
    if (this.step() === 'done' || !this.values()) return this.close();
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set(null);
    try {
      await (this.step() === 'values' ? this.check() : this.save());
    } catch (error) {
      this.error.set(errorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }

  private body() {
    return { model: this.model(), values: this.rows().map((r) => r.rule) };
  }

  private async check(): Promise<void> {
    const preview = await firstValueFrom(this.http.post<GroupPreview>('/api/sensors/groups/preview', { ids: this.ids, ...this.body() }));
    if (preview.problem) return this.error.set(preview.problem);
    // Revenu corriger une valeur : ce qui était écrit ici reste. Un capteur devenu différent se décoche.
    const before = new Map(this.lines().map((l) => [l.id, l]));
    this.lines.set(preview.sensors.map((s) => {
      const old = before.get(s.id);
      return { id: s.id, name: old?.name ?? s.name, placeId: old?.placeId ?? s.placeId, text: readingShort(s.items), odd: s.odd, note: s.note, on: old && old.odd === s.odd ? old.on : !s.odd };
    }).sort((a, b) => Number(!!b.odd) - Number(!!a.odd)));
    this.step.set('check');
  }

  private async save(): Promise<void> {
    if (!this.chosen().length) return this.error.set(t('Choisissez au moins un capteur.'));
    const sensors = this.chosen().map(({ id, name, placeId }) => ({ id, name, placeId }));
    this.outcome.set(await firstValueFrom(this.http.post<Outcome>('/api/sensors/groups', { ...this.body(), sensors })));
    this.done = this.outcome()!.done > 0;
    this.step.set('done');
  }
}
