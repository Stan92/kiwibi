import { HttpClient, httpResource } from '@angular/common/http';
import { Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { withUnit } from '../../core/catalog';
import { errorMessage } from '../../core/errors';
import { MAX_CONTROLS, MachineControl, MachineModel, MachineView, MachineWay, ModelFound, numberText } from '../../core/machines';
import { Toasts } from '../../core/toasts';
import { t } from '../../core/translation';
import { Band } from '../../shared/band';
import { Dialogs } from '../../shared/dialogs';
import { PasswordDialog } from '../../shared/password-dialog';
import { MachineControlForm } from './machine-control';

/** Ce que l'on peut écrire dans une machine. Trois accords : le boîtier, la machine, puis chaque commande. */
@Component({
  imports: [Band, MachineControlForm, TranslatePipe],
  template: `
    <kiwibi-band [heading]="'Commander la machine' | translate" [parent]="{ name: 'Sa page' | translate, link: '/devices/' + id() }" />
    <div class="kb-content kb-guide">
      @if (failure(); as text) { <div class="kb-alert" role="alert"><i class="bi bi-exclamation-triangle" aria-hidden="true"></i>{{ text }}</div> }
      @if (machine(); as m) {
        @if (draft(); as one) {
          <div><button type="button" class="btn btn-plain" (click)="draft.set(null)"><i class="bi bi-chevron-left me-1" aria-hidden="true"></i>{{ 'Ses commandes' | translate }}</button></div>
          <kiwibi-machine-control [way]="way()!" [given]="one.control" [busy]="busy()" [problem]="problem()" (done)="keep($event, one.control)" />
        } @else {
          @if (!m.sheet.commanded) {
            <div class="kb-alert" role="note">
              <i class="bi bi-exclamation-triangle" aria-hidden="true"></i>
              <span><strong>{{ 'Un mauvais ordre peut abîmer une machine, ou blesser.' | translate }}</strong>
                {{ "Kiwibi n'est pas une sécurité : l'arrêt d'urgence et les protections restent dans la machine." | translate }}</span>
            </div>
          }
          <section class="card mb-0" [attr.aria-label]="'Trois accords' | translate">
            <div class="card-header"><h2 class="h3 mb-0">{{ 'Trois accords' | translate }}</h2></div>
            <ul class="list-unstyled mb-0">
              @for (step of steps(); track step.name) {
                <li class="card-body border-top d-flex align-items-start gap-3">
                  <i class="bi fs-4" [class]="step.done ? 'bi-check-circle text-success' : 'bi-circle text-secondary'" aria-hidden="true"></i>
                  <span class="kb-shrink flex-grow-1"><strong class="d-block">{{ step.name }}<span class="visually-hidden"> : {{ step.done ? ('donné' | translate) : ('à donner' | translate) }}</span></strong>
                    <span class="small text-secondary">{{ step.detail }}</span></span>
                </li>
              }
            </ul>
            @if (!m.boxWrites) {
              <div class="card-body border-top d-grid gap-2">
                <p class="mb-0">{{ "Près du boîtier, ajoutez cette ligne à son fichier .env, puis relancez-le avec « docker compose up -d ». Kiwibi ne peut pas le faire à votre place : c'est voulu." | translate }}</p>
                <code class="d-block text-break">MACHINE_WRITES=true</code>
              </div>
            } @else if (!m.sheet.commanded) {
              <div class="card-body border-top"><button type="button" class="btn btn-primary" (click)="allow()">{{ 'Permettre de la commander' | translate }}</button></div>
            }
          </section>

          @if (m.sheet.commanded) {
            <section class="card mb-0" [attr.aria-label]="'Ses commandes' | translate">
              <div class="card-header"><h2 class="h3 mb-0">{{ 'Ses commandes' | translate }}</h2></div>
              <ul class="list-unstyled mb-0">
                @for (row of rows(); track row.control.spot) {
                  <li class="card-body border-top d-flex align-items-center gap-2">
                    <span class="kb-shrink flex-grow-1"><strong class="d-block text-break">{{ row.control.name }}</strong><span class="small text-secondary">{{ row.detail }}</span></span>
                    <button type="button" class="btn btn-plain btn-icon" [attr.aria-label]="row.change" [title]="row.change" (click)="open(row.control)"><i class="bi bi-pencil" aria-hidden="true"></i></button>
                    <button type="button" class="btn btn-plain btn-icon" [attr.aria-label]="row.drop" [title]="row.drop" (click)="remove(row.control)"><i class="bi bi-x-lg" aria-hidden="true"></i></button>
                  </li>
                } @empty { <li class="card-body border-top text-secondary">{{ "Aucune pour l'instant. Ajoutez seulement ce dont vous avez besoin." | translate }}</li> }
              </ul>
              <div class="card-body border-top d-flex flex-wrap gap-2">
                <button type="button" class="btn btn-primary" [disabled]="full()" (click)="open(null)"><i class="bi bi-plus-lg me-2" aria-hidden="true"></i>{{ 'Ajouter une commande' | translate }}</button>
                <button type="button" class="btn btn-plain" (click)="forbid()"><i class="bi bi-lock me-2" aria-hidden="true"></i>{{ 'Ne plus commander' | translate }}</button>
              </div>
            </section>
            @if (suggested().length) {
              <section class="card mb-0" [attr.aria-label]="'Proposées par sa fiche' | translate">
                <div class="card-body d-grid gap-2">
                  <h2 class="h3 mb-0">{{ 'Proposées par sa fiche' | translate }}</h2>
                  <p class="small text-secondary mb-0">{{ 'Écrites par la bibliothèque, souvent en anglais. Vérifiez chacune dans la notice.' | translate }}</p>
                  <div class="kb-choices">
                    @for (one of suggested(); track one.spot) {
                      <button type="button" [disabled]="full()" (click)="open(one)">
                        <span class="kb-kind switch"><i class="bi bi-sliders" aria-hidden="true"></i></span>
                        <span><strong>{{ one.name }}</strong><span class="detail">{{ detailOf(one) }}</span></span>
                      </button>
                    }
                  </div>
                </div>
              </section>
            }
          }
        }
      } @else if (!failure()) { <p class="text-secondary" role="status">{{ 'Chargement…' | translate }}</p> }
    </div>
  `,
})
export class MachineControls {
  readonly id = input.required<string>();

  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);
  private readonly toasts = inject(Toasts);
  private readonly url = computed(() => `/api/machines/${encodeURIComponent(this.id())}`);
  private readonly resource = httpResource<MachineView>(() => this.url());
  protected readonly machine = computed(() => (this.resource.hasValue() ? this.resource.value() : null));
  protected readonly failure = computed(() => (this.resource.error() ? errorMessage(this.resource.error()) : null));

  /** La commande que l'on décrit ; « control » à null : une nouvelle. */
  protected readonly draft = signal<{ control: MachineControl | null } | null>(null);
  protected readonly busy = signal(false);
  protected readonly problem = signal<string | null>(null);
  private readonly model = signal<MachineModel | null>(null);

  protected readonly way = computed<MachineWay | null>(() => {
    const m = this.machine();
    return m && { boxId: m.boxId ?? '', line: m.sheet.line, unit: m.sheet.unit, speed: m.sheet.speed, parity: m.sheet.parity, stopBits: m.sheet.stopBits };
  });
  private readonly controls = computed(() => this.machine()?.sheet.controls ?? []);
  protected readonly full = computed(() => this.controls().length >= MAX_CONTROLS);
  protected readonly rows = computed(() => this.controls().map((control) => ({
    control, detail: this.detailOf(control), change: t('Modifier {{name}}', { name: control.name }), drop: t('Retirer {{name}}', { name: control.name }),
  })));
  protected readonly suggested = computed(() => {
    const taken = new Set(this.controls().map((c) => c.spot));
    return (this.model()?.controls ?? []).filter((c) => !taken.has(c.spot)).slice(0, 40);
  });
  protected readonly steps = computed(() => {
    const m = this.machine()!;
    const box = m.boxName ?? t('Le boîtier');
    return [
      { name: box, done: m.boxWrites, detail: m.boxWrites ? t('Il peut écrire : réglé sur place.') : t("Il ne fait que lire. C'est réglé sur place, à l'installation.") },
      { name: t('Cette machine'), done: !!m.sheet.commanded, detail: t('Permis ici, avec votre mot de passe.') },
      { name: t('Chaque commande'), done: !!m.sheet.commanded && this.controls().length > 0, detail: t('Ajoutée une par une, avec ses limites.') },
    ];
  });

  constructor() {
    // Une fois la machine permise seulement : sa fiche, si elle vient d'un modèle connu.
    effect(() => {
      const sheet = this.machine()?.sheet;
      if (sheet?.commanded && sheet.rule.model) untracked(() => void this.findModel(sheet.rule.model!));
    });
  }

  private async findModel(name: string): Promise<void> {
    if (this.model()) return;
    try {
      const { found } = await firstValueFrom(this.http.get<{ found: ModelFound[] }>('/api/machines/models', { params: { search: name } }));
      if (!found.length) return;
      const model = await firstValueFrom(this.http.post<MachineModel>('/api/machines/models', { id: found[0].id }));
      if (model.name === name) this.model.set(model);
    } catch { /* la notice suffit */ }
  }

  protected detailOf(control: MachineControl): string {
    const what = control.kind === 'switch' ? t('Marche ou arrêt') : control.kind === 'button' ? t('Un appui')
      : control.min === null || control.max === null ? t('Un nombre, limites à donner')
      : t('De {{min}} à {{max}}', { min: numberText(control.min, 6), max: withUnit(numberText(control.max, 6), control.unit) });
    return [what, control.automated ? t('automatismes') : '', control.assisted ? 'Kiwa' : ''].filter(Boolean).join(' · ');
  }

  protected open(control: MachineControl | null): void {
    this.problem.set(null);
    this.draft.set({ control });
  }

  protected async allow(): Promise<void> {
    const { done } = await this.dialogs.open(PasswordDialog, {
      heading: t('Permettre de la commander'), label: t('Permettre'),
      text: t('Kiwibi pourra changer les seuls réglages que vous ajouterez, dans les limites que vous donnerez.'),
      points: [t("L'arrêt d'urgence et les protections restent dans la machine."), t('Vous pourrez retirer cet accord à tout moment.')],
      pledge: t("J'ai le droit de commander cette machine, et je sais ce que font ses réglages."),
      action: (password: string) => firstValueFrom(this.http.put(`${this.url()}/controls`, { allowed: true, password })),
    });
    if (done) this.resource.reload();
  }

  protected async forbid(): Promise<void> {
    const done = await this.dialogs.confirm(
      t('Ne plus commander'), t("La machine ne recevra plus rien de Kiwibi, et les automatismes qui la commandent n'auront plus d'effet. Ses mesures continuent d'arriver."),
      t('Ne plus commander'), () => firstValueFrom(this.http.put(`${this.url()}/controls`, { allowed: false })));
    if (done) this.resource.reload();
  }

  protected async remove(control: MachineControl): Promise<void> {
    const done = await this.dialogs.confirm(
      t('Retirer une commande'), t("« {{name}} » ne pourra plus être réglé d'ici, ni par un automatisme.", { name: control.name }), t('Retirer'),
      () => this.write(this.controls().filter((c) => c.spot !== control.spot)));
    if (done) this.resource.reload();
  }

  /** « before » : celle que l'on modifiait, ou une proposition de la fiche. */
  protected async keep(control: MachineControl, before: MachineControl | null): Promise<void> {
    if (this.busy()) return;
    const known = before !== null && this.controls().some((c) => c.spot === before.spot);
    this.busy.set(true);
    this.problem.set(null);
    try {
      await this.write(known ? this.controls().map((c) => (c.spot === before.spot ? control : c)) : [...this.controls(), control]);
      this.toasts.success(t('« {{name}} » est sur la page de la machine.', { name: control.name }));
      this.draft.set(null);
      this.resource.reload();
    } catch (error) {
      this.problem.set(errorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }

  private write(controls: MachineControl[]): Promise<unknown> {
    return firstValueFrom(this.http.put(this.url(), { ...this.machine()!.sheet, controls }));
  }
}
