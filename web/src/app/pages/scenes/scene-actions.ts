import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { errorMessage } from '../../core/errors';
import { locale } from '../../core/locale';
import { Automations, launching } from '../../core/scenarios';
import { Scene, Scenes } from '../../core/scenes';
import { Toasts } from '../../core/toasts';
import { t } from '../../core/translation';
import { Trash } from '../../core/trash';
import { Dialogs } from '../../shared/dialogs';

/** Ce qui se fait d'une ambiance, sur l'accueil comme dans « Automatismes ». Les fenêtres ne sont chargées que si l'on s'en sert. */
@Injectable({ providedIn: 'root' })
export class SceneActions {
  private readonly dialogs = inject(Dialogs);
  private readonly http = inject(HttpClient);
  private readonly scenes = inject(Scenes);
  private readonly toasts = inject(Toasts);
  private readonly trash = inject(Trash);

  readonly busy = signal(false);

  async launch(scene: Scene, undo = false): Promise<void> {
    const { SceneRunDialog } = await import('./scene-run');
    await this.dialogs.open(SceneRunDialog, { scene, undo });
  }

  /** Null : une nouvelle. Rend l'ambiance enregistrée, ou null si la fenêtre a été abandonnée. */
  async edit(scene: Scene | null): Promise<Scene | null> {
    if (this.busy()) return null;
    this.busy.set(true);
    try {
      const [{ SceneDialog }, things] = await Promise.all([import('./scene-dialog'), this.scenes.things()]);
      this.busy.set(false);
      const { saved, launch } = await this.dialogs.open(SceneDialog, { scene, things });
      if (saved && launch) await this.launch(saved);
      return saved;
    } catch (error) {
      this.toasts.failure(errorMessage(error));
      return null;
    } finally {
      this.busy.set(false);
    }
  }

  async remove(scene: Scene): Promise<void> {
    // Sans leur liste, on ne confirme pas à l'aveugle : ces automatismes s'arrêteront.
    let using: string[];
    try {
      using = launching(scene, await firstValueFrom(this.http.get<Automations>('/api/automations')));
    } catch (error) {
      this.toasts.failure(errorMessage(error));
      return;
    }
    const names = new Intl.ListFormat(locale()).format(using);
    const stopped = !using.length ? '' : ' ' + (using.length === 1 ? t("Un automatisme la lance et s'arrêtera : {{names}}.", { names })
      : t("{{count}} automatismes la lancent et s'arrêteront : {{names}}.", { count: using.length, names }));
    void this.trash.put({
      kind: 'scene', id: scene.id, name: scene.name, heading: t('Mettre cette ambiance à la corbeille ?'),
      text: t('« {{name}} » ne pourra plus être lancée.', { name: scene.name }) + stopped, url: `/api/scenes/${scene.id}`, after: () => this.scenes.reload(),
    });
  }
}
