import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { errorMessage } from '../../core/errors';
import { Sensor, SensorAccess, Sensors } from '../../core/sensors';
import { Toasts } from '../../core/toasts';
import { t } from '../../core/translation';
import { Dialogs } from '../../shared/dialogs';
import { MessagesDialog } from './messages-dialog';
import { ExampleDialog, SensorAccessDialog, SensorDialog } from './sensor-dialogs';

/** Ce qu'on peut faire d'un capteur du commerce pas encore qualifié. */
@Injectable({ providedIn: 'root' })
export class SensorActions {
  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);
  private readonly toasts = inject(Toasts);
  private readonly sensors = inject(Sensors);

  /** En ajoute un, ou plusieurs à la suite. Rend vrai si au moins un a été ajouté. */
  async add(): Promise<boolean> {
    let placeId = '';
    for (let added = false; ; added = true) {
      const dialog: SensorDialog = await this.dialogs.open(SensorDialog, { placeId });
      if (!dialog.access) return added;
      placeId = dialog.placeId;
      this.sensors.reload();
      const shown = await this.dialogs.open(SensorAccessDialog, { access: dialog.access });
      if (shown.next) continue;
      if (shown.read) await this.read(dialog.access);
      return true;
    }
  }

  async edit(sensor: Sensor): Promise<void> {
    if ((await this.dialogs.open(SensorDialog, { sensor })).done) this.sensors.reload();
  }

  async read(sensor: Pick<Sensor, 'id' | 'name'>): Promise<void> {
    await this.dialogs.open(MessagesDialog, { sensor }, true);
  }

  async paste(sensor: Sensor): Promise<void> {
    if (!(await this.dialogs.open(ExampleDialog, { sensorId: sensor.id })).done) return;
    this.sensors.reload();
    await this.read(sensor);
  }

  async renew(sensor: Sensor): Promise<void> {
    let access: SensorAccess | null = null;
    await this.dialogs.confirm(
      t('Changer le mot de passe'),
      t("« {{name}} » ne pourra plus envoyer ses messages avant d'avoir reçu le nouveau mot de passe.", { name: sensor.name }),
      t('Changer le mot de passe'),
      async () => { access = await firstValueFrom(this.http.post<SensorAccess>(`/api/sensors/${sensor.id}/password`, null)); },
    );
    if (access) await this.dialogs.open(SensorAccessDialog, { access, renewed: true });
  }

  async suspend(sensor: Sensor): Promise<void> {
    try {
      await firstValueFrom(this.http.post(`/api/sensors/${sensor.id}/suspend`, { suspended: !sensor.suspended }));
      this.sensors.reload();
    } catch (error) {
      this.toasts.failure(errorMessage(error));
    }
  }

  async remove(sensor: Sensor): Promise<void> {
    const sure = await this.dialogs.confirm(
      t('Supprimer un capteur'),
      t("« {{name}} » ne pourra plus se connecter, et ses messages sont effacés. C'est définitif.", { name: sensor.name }),
      t('Supprimer'),
      () => firstValueFrom(this.http.delete(`/api/sensors/${sensor.id}`)),
    );
    if (sure) this.sensors.reload();
  }
}
