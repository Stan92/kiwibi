import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { errorMessage } from '../../core/errors';
import { Home, Homes } from '../../core/homes';
import { Park } from '../../core/park';
import { Sensor, SensorAccess, Sensors } from '../../core/sensors';
import { Toasts } from '../../core/toasts';
import { t } from '../../core/translation';
import { Dialogs } from '../../shared/dialogs';
import { AddChoice, Addition } from './add-choice';
import { HomeAccessDialog, HomeDevicesDialog, HomeDialog } from './home-dialogs';
import { MessagesDialog } from './messages-dialog';
import { QualifyDialog } from './qualify-dialog';
import { ExampleDialog, SensorAccessDialog, SensorDialog } from './sensor-dialogs';
import { SilenceDialog } from './silence-dialog';

/** Ce qu'on peut faire d'un capteur du commerce. */
@Injectable({ providedIn: 'root' })
export class SensorActions {
  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);
  private readonly toasts = inject(Toasts);
  private readonly sensors = inject(Sensors);
  private readonly homes = inject(Homes);
  private readonly park = inject(Park);
  private readonly router = inject(Router);

  /** Une carte, un capteur du commerce ou un Zigbee2MQTT ? Null : rien. */
  async choose(): Promise<Addition | null> {
    return (await this.dialogs.open(AddChoice, {})).choice;
  }

  /** Relie un Zigbee2MQTT, puis propose ses appareils dès qu'il se connecte. Rend vrai s'il a été ajouté. */
  async addHome(): Promise<boolean> {
    const { access } = await this.dialogs.open(HomeDialog, {});
    if (!access) return false;
    this.homes.reload();
    const { arrived } = await this.dialogs.open(HomeAccessDialog, { access });
    const home = arrived ? this.homes.all()?.find((h) => h.id === access.id) : undefined;
    if (home) await this.admitThings(home);
    return true;
  }

  /** Fait entrer des appareils d'un Zigbee2MQTT. Rend vrai si c'est fait. */
  async admitThings(home: Home): Promise<boolean> {
    if (!(await this.dialogs.open(HomeDevicesDialog, { home }, true)).done) return false;
    this.homes.reload();
    this.park.reload();
    this.toasts.success(t('Ajoutés.'));
    return true;
  }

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

  /** Dire ce que veulent dire ses valeurs. Rend vrai si c'est enregistré. */
  async qualify(sensor: Pick<Sensor, 'id' | 'name'>): Promise<boolean> {
    return (await this.dialogs.open(QualifyDialog, { sensor }, true)).done;
  }

  /** La première fois : il devient un appareil, et sa page s'ouvre. */
  async admit(sensor: Sensor): Promise<void> {
    if (!(await this.qualify(sensor))) return;
    this.sensors.reload();
    this.park.reload();
    this.toasts.success(t('« {{name}} » est prêt.', { name: sensor.name }));
    await this.router.navigate(['/devices', sensor.id]);
  }

  async silence(sensor: Pick<Sensor, 'id' | 'name'>): Promise<boolean> {
    return (await this.dialogs.open(SilenceDialog, { sensor })).done;
  }

  async paste(sensor: Sensor): Promise<void> {
    if (!(await this.dialogs.open(ExampleDialog, { sensorId: sensor.id })).done) return;
    this.sensors.reload();
    await this.admit(sensor);
  }

  /** « zigbee » : un Zigbee2MQTT, dont tous les appareils seront coupés en attendant. */
  async renew(sensor: Pick<Sensor, 'id' | 'name'>, zigbee = false): Promise<void> {
    let access: SensorAccess | null = null;
    await this.dialogs.confirm(
      t('Changer le mot de passe'),
      zigbee ? t("« {{name}} » et tous ses appareils sont coupés de Kiwibi jusqu'à ce que vous y recopiiez le nouveau mot de passe.", { name: sensor.name })
        : t("« {{name}} » ne pourra plus envoyer ses messages avant d'avoir reçu le nouveau mot de passe.", { name: sensor.name }),
      t('Changer le mot de passe'),
      async () => { access = await firstValueFrom(this.http.post<SensorAccess>(`/api/sensors/${sensor.id}/password`, null)); },
    );
    if (access) await this.dialogs.open<SensorAccessDialog | HomeAccessDialog>(zigbee ? HomeAccessDialog : SensorAccessDialog, { access, renewed: true });
  }

  /** Permettre de commander une prise, ou l'interdire de nouveau. Rend vrai si c'est fait. */
  async command(sensor: Pick<Sensor, 'id' | 'name' | 'commanded'>): Promise<boolean> {
    const allowed = !sensor.commanded;
    const save = () => firstValueFrom(this.http.put(`/api/sensors/${sensor.id}/commands`, { allowed }));
    return allowed
      ? this.dialogs.confirm(
        t('Commander depuis Kiwibi'),
        t("« {{name}} » pourra s'allumer et s'éteindre d'ici, à la main ou par un automatisme. Ne le permettez pas pour ce qui ne doit jamais se couper : un congélateur, un chauffage, un appareil médical.", { name: sensor.name }),
        t('Permettre'), save)
      : this.dialogs.confirm(
        t('Ne plus commander'),
        t("« {{name}} » ne recevra plus rien de Kiwibi, et les automatismes qui le commandent n'auront plus d'effet sur lui. Ses mesures continuent d'arriver.", { name: sensor.name }),
        t('Ne plus commander'), save);
  }

  async suspend(sensor: Pick<Sensor, 'id' | 'suspended'>): Promise<void> {
    try {
      await firstValueFrom(this.http.post(`/api/sensors/${sensor.id}/suspend`, { suspended: !sensor.suspended }));
      this.sensors.reload();
      this.homes.reload();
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
