import { CdkDrag, CdkDragDrop, CdkDragHandle, CdkDropList, moveItemInArray } from '@angular/cdk/drag-drop';
import { HttpClient, httpResource } from '@angular/common/http';
import { Component, ElementRef, Injector, afterNextRender, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { BsDropdownModule } from 'ngx-bootstrap/dropdown';
import { firstValueFrom } from 'rxjs';
import { Catalog } from '../../core/catalog';
import { errorMessage } from '../../core/errors';
import { latest } from '../../core/latest';
import { Device } from '../../core/models';
import { Park } from '../../core/park';
import { Scenes } from '../../core/scenes';
import { Session } from '../../core/session';
import { Toasts } from '../../core/toasts';
import { t } from '../../core/translation';
import {
  MAX_WIDGETS, WallButtonChoice, WallScreen, WallSettings, WallWidget, WidgetSize, isCommand, liveCameras, widgetSizes,
} from '../../core/walls';
import { Band } from '../../shared/band';
import { Dialogs } from '../../shared/dialogs';
import { PasswordDialog } from '../../shared/password-dialog';
import { TimeField } from '../../shared/time-field';
import { WidgetDialog, widgetKinds } from './widget-dialog';
import { sizeNames } from './widget-sizes';

/** Un écran tout neuf : l'heure, « À voir », et rien d'autre à choisir. */
const STARTER: WallWidget[] = [{ kind: 'clock', size: 2 }, { kind: 'troubles', size: 2 }];

/**
 * Créer ou modifier un écran mural : ses réglages à gauche, à droite l'aperçu de l'écran, widget par widget, dans
 * l'ordre de la tablette. Un widget se déplace par sa poignée (au doigt, à la souris ou aux flèches du clavier) ; sa
 * taille, ses réglages et son retrait sont dans son menu. Rien n'est envoyé avant « Enregistrer ».
 */
@Component({
  imports: [Band, BsDropdownModule, CdkDrag, CdkDragHandle, CdkDropList, FormsModule, RouterLink, TimeField, TranslatePipe],
  template: `
    <kiwibi-band [heading]="heading()" [parent]="{ name: 'Écrans muraux' | translate, link: '/walls' }" />
    <div class="kb-content">
      @if (missing()) {
        <div class="kb-alert" role="alert">
          <i class="bi bi-exclamation-triangle" aria-hidden="true"></i>
          <span class="flex-grow-1">{{ "Cet écran mural n'existe plus." | translate }}</span>
          <a class="btn btn-plain" routerLink="/walls">{{ 'Retour à la liste' | translate }}</a>
        </div>
      } @else if (ready()) {
        <div class="kb-wall-editor">
          <section class="card" [attr.aria-label]="'Réglages' | translate">
            <div class="card-body">
              <label class="form-label" for="wall-name">{{ 'Nom' | translate }}</label>
              <input id="wall-name" class="form-control mb-3" maxlength="80" [ngModel]="name()" (ngModelChange)="name.set($event)" />

              <div class="form-check form-switch">
                <input class="form-check-input" type="checkbox" role="switch" id="wall-night" [ngModel]="night()" (ngModelChange)="night.set($event)" />
                <label class="form-check-label" for="wall-night">{{ 'Mode nuit' | translate }}</label>
              </div>
              <div class="form-text">{{ "Thème sombre et couleurs atténuées, à l'heure de la tablette." | translate }}</div>
              @if (night()) {
                <div class="kb-wall-night-times">
                  <div>
                    <div class="form-label">{{ 'De' | translate }}</div>
                    <kiwibi-time [label]="'Début de la nuit' | translate" [ngModel]="nightFrom()" (ngModelChange)="nightFrom.set($event)" />
                  </div>
                  <div>
                    <div class="form-label">{{ 'À' | translate }}</div>
                    <kiwibi-time [label]="'Fin de la nuit' | translate" [ngModel]="nightTo()" (ngModelChange)="nightTo.set($event)" />
                  </div>
                </div>
              }

              <hr />
              <div class="form-check form-switch">
                <input
                  class="form-check-input" type="checkbox" role="switch" id="wall-commands" [disabled]="commands() && buttonCount() > 0"
                  [ngModel]="commands()" (ngModelChange)="commands.set($event)"
                />
                <label class="form-check-label" for="wall-commands">{{ 'Permettre des boutons de commande' | translate }}</label>
              </div>
              <div class="form-text">
                @if (commands() && buttonCount()) {
                  {{ "Retirez d'abord les boutons de l'écran." | translate }}
                } @else {
                  {{ "Sans eux, l'écran ne fait que montrer." | translate }}
                }
              </div>
            </div>
          </section>

          <section class="card" [attr.aria-label]="'Composition' | translate">
            <div class="card-header kb-head">
              <h2 class="h3 mb-0">{{ 'Composition' | translate }}</h2>
              <div class="btn-group btn-group-sm" role="group" [attr.aria-label]="'Aperçu' | translate">
                <input type="radio" class="btn-check" name="wall-orientation" id="wall-landscape" [checked]="!portrait()" (change)="portrait.set(false)" />
                <label class="btn btn-outline-primary" for="wall-landscape"><i class="bi bi-tablet-landscape me-1" aria-hidden="true"></i>{{ 'Paysage' | translate }}</label>
                <input type="radio" class="btn-check" name="wall-orientation" id="wall-portrait" [checked]="portrait()" (change)="portrait.set(true)" />
                <label class="btn btn-outline-primary" for="wall-portrait"><i class="bi bi-tablet me-1" aria-hidden="true"></i>{{ 'Portrait' | translate }}</label>
              </div>
            </div>
            <div class="card-body">
              <p class="small text-secondary" id="widgets-hint">
                <i class="bi bi-info-circle me-1" aria-hidden="true"></i>{{ "Faites glisser un widget par sa poignée pour le changer de place. La tablette les montre dans cet ordre, de gauche à droite." | translate }}
              </p>
              <ul class="kb-wall-preview" [class.portrait]="portrait()" cdkDropList cdkDropListOrientation="mixed" (cdkDropListDropped)="drop($event)">
                @for (row of rows(); track row.key; let index = $index) {
                  <li
                    class="kb-wall-widget" [class]="'kb-size-' + row.widget.size" [attr.aria-label]="row.label" [attr.data-widget]="row.key"
                    cdkDrag cdkDragPreviewContainer="parent" [cdkDragStartDelay]="{ touch: 250, mouse: 0 }"
                  >
                    <div class="kb-wall-widget-top">
                      <button
                        type="button" class="kb-grip" cdkDragHandle aria-describedby="widgets-hint"
                        [attr.aria-label]="moveLabel(row.label, index + 1)" (keydown)="step($event, row.key)"
                      ><i class="bi bi-grip-vertical" aria-hidden="true"></i></button>
                      <i class="bi" [class]="row.icon" aria-hidden="true"></i>
                      <span class="kb-wall-widget-kind">{{ row.kind }}</span>
                      <div class="dropdown" dropdown container="body" placement="bottom right">
                        <button
                          type="button" class="btn btn-plain btn-icon btn-sm" dropdownToggle
                          [title]="'Actions' | translate" [attr.aria-label]="actionsLabel(row.label)"
                        ><i class="bi bi-three-dots" aria-hidden="true"></i></button>
                        <ul *dropdownMenu class="dropdown-menu dropdown-menu-end" role="menu">
                          <li><h3 class="dropdown-header">{{ 'Taille' | translate }}</h3></li>
                          @for (one of sizes; track one) {
                            <li role="menuitem">
                              <button type="button" class="dropdown-item" [class.active]="row.widget.size === one" (click)="resize(index, one)">
                                {{ sizeNames[one] | translate }}
                              </button>
                            </li>
                          }
                          <li><hr class="dropdown-divider" /></li>
                          @if (row.settable) {
                            <li role="menuitem">
                              <button type="button" class="dropdown-item" (click)="adjust(index)"><i class="bi bi-sliders me-2" aria-hidden="true"></i>{{ 'Régler' | translate }}</button>
                            </li>
                          }
                          <li role="menuitem">
                            <button type="button" class="dropdown-item text-danger" (click)="remove(index)"><i class="bi bi-trash me-2" aria-hidden="true"></i>{{ 'Retirer' | translate }}</button>
                          </li>
                        </ul>
                      </div>
                    </div>
                    <strong class="kb-wall-widget-what text-break">{{ row.what }}</strong>
                    @if (row.detail) {
                      <span class="small text-secondary text-break">{{ row.detail }}</span>
                    }
                  </li>
                }
                @if (widgets().length < max) {
                  <li class="kb-wall-widget kb-wall-add kb-size-1">
                    <button type="button" (click)="add()">
                      <i class="bi bi-plus-lg" aria-hidden="true"></i>{{ 'Ajouter un widget' | translate }}
                    </button>
                  </li>
                }
              </ul>
            </div>
          </section>
        </div>

        @if (error(); as message) {
          <div class="kb-alert" role="alert"><i class="bi bi-exclamation-triangle" aria-hidden="true"></i><span>{{ message }}</span></div>
        }
        <div class="kb-wall-editor-foot">
          <a class="btn btn-plain" routerLink="/walls">{{ 'Annuler' | translate }}</a>
          <button type="button" class="btn btn-primary" [disabled]="busy()" (click)="save()">
            {{ creating() ? ('Créer l\\'écran' | translate) : ('Enregistrer' | translate) }}
          </button>
        </div>
      } @else {
        <p class="text-secondary">{{ 'Chargement…' | translate }}</p>
      }
    </div>
  `,
})
export class WallEditor {
  /** L'identifiant de l'écran, ou « new ». */
  readonly wall = input.required<string>();

  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly dialogs = inject(Dialogs);
  private readonly toasts = inject(Toasts);
  private readonly session = inject(Session);
  private readonly park = inject(Park);
  private readonly catalog = inject(Catalog);
  private readonly scenes = inject(Scenes);
  private readonly host: ElementRef<HTMLElement> = inject(ElementRef);
  private readonly injector = inject(Injector);

  protected readonly sizes = widgetSizes;
  protected readonly sizeNames = sizeNames;
  protected readonly max = MAX_WIDGETS;
  protected readonly creating = computed(() => this.wall() === 'new');

  private readonly walls = httpResource<WallScreen[]>(() => (this.creating() ? undefined : '/api/walls'));
  private readonly devices = latest(httpResource<Device[]>(() => '/api/map/devices'));
  private readonly buttonChoices = latest(httpResource<WallButtonChoice[]>(() =>
    this.widgets().some((w) => w.kind === 'button') ? '/api/walls/buttons' : undefined));

  protected readonly name = signal('');
  protected readonly night = signal(true);
  protected readonly nightFrom = signal('22:00');
  protected readonly nightTo = signal('07:00');
  protected readonly commands = signal(false);
  protected readonly widgets = signal<WallWidget[]>([]);
  protected readonly portrait = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly loaded = signal(false);
  /** Ce qui a été lu ou enregistré : pour ne rien perdre en quittant. */
  private saved = '';
  /** Une clé stable par widget : le glisser-déposer suit le widget, pas son rang. */
  private keys: number[] = [];
  private next = 0;

  protected readonly current = computed(() => this.walls.hasValue() ? this.walls.value()?.find((w) => w.id === this.wall()) ?? null : null);
  protected readonly missing = computed(() => !this.creating() && this.walls.hasValue() && !this.current());
  protected readonly ready = computed(() => this.loaded());
  protected readonly heading = computed(() => (this.creating() ? t('Nouvel écran mural') : this.current()?.name ?? t('Écran mural')));
  protected readonly buttonCount = computed(() => this.widgets().filter(isCommand).length);

  constructor() {
    effect(() => {
      if (this.loaded()) return;
      if (this.creating()) untracked(() => this.fill(null));
      else {
        const wall = this.current();
        if (wall) untracked(() => this.fill(wall));
      }
    });
  }

  private fill(wall: WallScreen | null): void {
    this.name.set(wall?.name ?? '');
    this.night.set(wall ? !!wall.nightFrom : true);
    this.nightFrom.set(wall?.nightFrom ?? '22:00');
    this.nightTo.set(wall?.nightTo ?? '07:00');
    this.commands.set(wall?.commands ?? false);
    this.setWidgets(wall?.widgets ?? STARTER);
    this.saved = JSON.stringify(this.body());
    this.loaded.set(true);
  }

  private setWidgets(widgets: WallWidget[]): void {
    this.keys = widgets.map(() => this.next++);
    this.widgets.set(widgets);
  }

  /** Ce que la page montre de chaque widget : sa sorte, ce qu'il montre, de quoi le nommer. */
  protected readonly rows = computed(() => {
    const devices = new Map((this.devices() ?? []).map((d) => [d.id, d]));
    const buttons = this.buttonChoices() ?? [];
    return this.widgets().map((widget, index) => {
      const kind = widgetKinds.find((k) => k.kind === widget.kind)!;
      const device = widget.deviceId ? devices.get(widget.deviceId) : undefined;
      const deviceName = device?.name ?? (widget.deviceId ? t('Appareil') : '');
      let what = t(kind.name);
      let detail: string | null = null;
      if (widget.kind === 'place' || widget.kind === 'mode' || widget.kind === 'faults') what = widget.placeId ? this.park.placeName(widget.placeId) : what;
      else if (widget.kind === 'value' || widget.kind === 'chart') {
        what = this.catalog.of(widget.deviceId).name(widget.metric ?? '');
        detail = deviceName;
      } else if (widget.kind === 'button') {
        what = buttons.find((b) => b.deviceId === widget.deviceId && b.type === widget.type && (b.element ?? null) === (widget.element ?? null))?.name
          ?? deviceName;
        detail = deviceName;
      } else if (widget.kind === 'scene') {
        const scene = this.scenes.all()?.find((s) => s.id === widget.sceneId);
        if (scene) [what, detail] = [scene.name, this.park.placeName(scene.placeId)];
        else if (this.scenes.all()) detail = t("Cette ambiance n'existe plus.");
      } else if (widget.deviceId) what = deviceName;
      if (device && !detail) detail = this.park.placeName(device.placeId);
      if (widget.live) detail = t('{{place}} · direct permis', { place: detail ?? '' });
      return {
        key: this.keys[index], widget, icon: kind.icon, kind: t(kind.name), what, detail,
        label: what === t(kind.name) ? what : `${t(kind.name)} : ${what}`,
        settable: !['clock', 'weather', 'troubles'].includes(widget.kind),
      };
    });
  });

  protected moveLabel(label: string, at: number): string {
    return t('Déplacer {{name}}, place {{at}} sur {{count}}', { name: label, at, count: this.widgets().length });
  }

  protected actionsLabel(label: string): string {
    return t('Actions de {{name}}', { name: label });
  }

  protected drop(event: CdkDragDrop<unknown>): void {
    this.move(event.previousIndex, event.currentIndex);
  }

  /** Au clavier : chaque flèche déplace le widget d'une place ; la poignée garde la main pour continuer. */
  protected step(event: KeyboardEvent, key: number): void {
    const by = ({ ArrowLeft: -1, ArrowUp: -1, ArrowRight: 1, ArrowDown: 1 } as Record<string, number>)[event.key];
    if (!by) return;
    event.preventDefault();
    const from = this.keys.indexOf(key);
    this.move(from, Math.max(0, Math.min(this.keys.length - 1, from + by)));
    afterNextRender(() => this.host.nativeElement.querySelector<HTMLElement>(`[data-widget="${key}"] .kb-grip`)?.focus(), {
      injector: this.injector,
    });
  }

  private move(from: number, to: number): void {
    if (from === to || to >= this.widgets().length) return;
    moveItemInArray(this.keys, from, to);
    this.widgets.update((all) => {
      const next = [...all];
      moveItemInArray(next, from, to);
      return next;
    });
  }

  protected resize(index: number, size: WidgetSize): void {
    this.widgets.update((all) => all.map((w, i) => (i === index ? { ...w, size } : w)));
  }

  protected remove(index: number): void {
    this.keys.splice(index, 1);
    this.widgets.update((all) => all.filter((_, i) => i !== index));
  }

  protected async add(): Promise<void> {
    const dialog = await this.dialogs.open(WidgetDialog, { present: this.widgets().map((w) => w.kind), commands: this.commands() });
    if (!dialog.result) return;
    this.keys.push(this.next++);
    this.widgets.update((all) => [...all, dialog.result!]);
  }

  protected async adjust(index: number): Promise<void> {
    const dialog = await this.dialogs.open(WidgetDialog, { widget: this.widgets()[index], commands: this.commands() });
    if (dialog.result) this.widgets.update((all) => all.map((w, i) => (i === index ? dialog.result! : w)));
  }

  private body(): WallSettings {
    return {
      name: this.name().trim(), commands: this.commands(), widgets: this.widgets(),
      nightFrom: this.night() ? this.nightFrom() || null : null, nightTo: this.night() ? this.nightTo() || null : null,
    };
  }

  protected async save(): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set(null);
    const body = this.body();
    try {
      const wall = await this.send(body);
      if (!wall) return;
      this.saved = JSON.stringify(body);
      this.toasts.success(t('Écran mural enregistré.'));
      // Tout juste créé : la liste propose aussitôt son code.
      await this.router.navigate(['/walls'], this.creating() ? { state: { link: wall } } : {});
    } catch (error) {
      this.error.set(errorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }

  /** Null si la personne renonce : permettre une caméra de plus en direct redemande son mot de passe. */
  private async send(body: WallSettings): Promise<WallScreen | null> {
    const put = (password?: string) => firstValueFrom(this.creating()
      ? this.http.post<WallScreen>('/api/walls', { ...body, password }) : this.http.put<WallScreen>(`/api/walls/${this.wall()}`, { ...body, password }));
    const before = liveCameras(this.current()?.widgets ?? []);
    const added = [...new Set(liveCameras(body.widgets))].filter((id) => !before.includes(id));
    // Sans nom, le serveur refusera : autant le dire avant de demander un mot de passe.
    if (!added.length || !body.name) return put();
    const names = added.map((id) => (this.devices() ?? []).find((d) => d.id === id)?.name ?? t('Appareil')).join(', ');
    let wall: WallScreen | null = null;
    await this.dialogs.open(PasswordDialog, {
      heading: t('Permettre le direct sur cet écran'), label: t('Permettre'),
      text: t('« {{wall}} » pourra montrer en direct : {{names}}.', { wall: body.name, names }),
      points: [
        t('Toute personne devant cette tablette pourra regarder, sans se connecter.'),
        t("L'image se referme seule au bout de quelques minutes. Rien n'est enregistré."),
        t("Chaque ouverture est notée au nom de l'écran : Kiwibi ne sait pas qui l'a touché."),
      ],
      action: async (password: string) => (wall = await put(password)),
    });
    return wall;
  }

  /** Faux s'il faut rester : on ne perd pas une saisie sans le vouloir. */
  async mayLeave(): Promise<boolean> {
    if (!this.loaded() || !this.session.signedIn() || JSON.stringify(this.body()) === this.saved) return true;
    return this.dialogs.confirm(t('Quitter sans enregistrer'), t('Ce que vous avez changé dans cet écran sera perdu.'), t('Quitter'), async () => {});
  }
}
