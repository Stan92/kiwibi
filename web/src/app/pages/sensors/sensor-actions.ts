import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { errorMessage } from '../../core/errors';
import { HomeWay } from '../../core/guides';
import { Home, Homes, addable } from '../../core/homes';
import { Park } from '../../core/park';
import { Sensor, SensorAccess, SensorGroup, Sensors } from '../../core/sensors';
import { Toasts } from '../../core/toasts';
import { t } from '../../core/translation';
import { Dialogs } from '../../shared/dialogs';
import { AddChoice } from './add-choice';
import { RelayModelsDialog } from './auto-model';
import { GroupDialog } from './group-dialog';
import { HomeAccessDialog, HomeDevicesDialog, HomeDialog } from './home-dialogs';
import { KeyDialog } from './key-address';
import { MessagesDialog } from './messages-dialog';
import { QualifyDialog } from './qualify-dialog';
import { RelayAccessDialog } from './relay-dialogs';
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

  /** Un appareil du catalogue, ou une carte, un capteur du commerce, un Zigbee2MQTT ? Tout est null : fermée sans choisir. */
  choose(): Promise<Pick<AddChoice, 'choice' | 'found' | 'heard'>> {
    return this.dialogs.open(AddChoice, {});
  }

  /** Relie un Zigbee2MQTT, puis propose ses appareils dès qu'il se connecte. « way » : depuis le guide, qui sait ce que la personne a déjà. */
  async addHome(way?: HomeWay): Promise<boolean> {
    const { access } = await this.dialogs.open(HomeDialog, { guided: !!way });
    if (!access) return false;
    this.homes.reload();
    const { arrived } = await this.dialogs.open(HomeAccessDialog, { access, way });
    const home = arrived ? this.homes.all()?.find((h) => h.id === access.id) : undefined;
    // Tout neuf, il n'a encore aucun appareil : rien à choisir.
    if (home && addable(home).length) await this.admitThings(home);
    else if (home) this.toasts.success(t('« {{name}} » est relié à Kiwibi.', { name: home.name }));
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

  /** Crée un capteur, sans montrer son mot de passe : c'est à l'appelant de le faire. Null : abandonné. */
  async create(): Promise<SensorAccess | null> {
    const { access } = await this.dialogs.open(SensorDialog, {});
    if (access) this.sensors.reload();
    return access;
  }

  /** En ajoute un, ou plusieurs à la suite. « called » : le nom proposé pour le premier. Rend vrai si au moins un a été ajouté. */
  async add(called = ''): Promise<boolean> {
    let placeId = '';
    for (let added = false; ; added = true) {
      const dialog: SensorDialog = await this.dialogs.open(SensorDialog, { placeId, called: added ? '' : called });
      if (!dialog.access) return added;
      placeId = dialog.placeId;
      this.sensors.reload();
      const shown = await this.dialogs.open(SensorAccessDialog, { access: dialog.access });
      if (shown.next) continue;
      if (shown.read) await this.read(dialog.access);
      return true;
    }
  }

  /** Relie un serveur LoRaWAN. « read » : ses capteurs sont là, les montrer. Null : abandonné. */
  async addRelay(): Promise<Pick<RelayAccessDialog, 'access' | 'read'> | null> {
    const { access } = await this.dialogs.open(SensorDialog, { relay: true, called: t('Serveur LoRaWAN') });
    if (!access) return null;
    const shown = await this.dialogs.open(RelayAccessDialog, { access });
    this.sensors.reload();
    return shown;
  }

  async renewRelay(relay: Pick<Sensor, 'id' | 'name'>): Promise<void> {
    const access = await this.newPassword(relay, t("« {{name}} » et tous ses capteurs sont coupés de Kiwibi jusqu'à ce que vous y recopiiez le nouveau mot de passe.", { name: relay.name }));
    if (access) await this.dialogs.open(RelayAccessDialog, { access, renewed: true });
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

  /** Plusieurs capteurs qui se ressemblent, en une fois. */
  async qualifyGroup(group: SensorGroup): Promise<void> {
    if (!(await this.dialogs.open(GroupDialog, { ids: group.ids, announced: group.model }, true)).done) return;
    this.sensors.reload();
    this.park.reload();
  }

  /** Le même modèle qu'un autre : ses réglages, sans les revoir. */
  async accept(sensor: Pick<Sensor, 'id' | 'name'>): Promise<void> {
    try {
      await firstValueFrom(this.http.post(`/api/sensors/${sensor.id}/accept`, null));
      this.settled(sensor);
    } catch (error) {
      this.toasts.failure(errorMessage(error));
      this.sensors.reload();
    }
  }

  /** Les modèles dont les nouveaux capteurs entrent tout seuls. */
  async newcomers(relay: { id: string }): Promise<void> {
    await this.dialogs.open(RelayModelsDialog, { relay });
  }

  /** La première fois : il devient un appareil, et sa page s'ouvre. */
  async admit(sensor: Sensor): Promise<void> {
    if (!(await this.qualify(sensor))) return;
    this.settled(sensor);
    await this.router.navigate(['/devices', sensor.id]);
  }

  /** Il vient de devenir un appareil. */
  settled(sensor: Pick<Sensor, 'name'>): void {
    this.sensors.reload();
    this.park.reload();
    this.toasts.success(t('« {{name}} » est prêt.', { name: sensor.name }));
  }

  async silence(sensor: Pick<Sensor, 'id' | 'name'>): Promise<boolean> {
    return (await this.dialogs.open(SilenceDialog, { sensor })).done;
  }

  async paste(sensor: Sensor): Promise<void> {
    if (!(await this.dialogs.open(ExampleDialog, { sensorId: sensor.id })).done) return;
    this.sensors.reload();
    await this.admit(sensor);
  }

  async renew(sensor: Pick<Sensor, 'id' | 'name'>, zigbee = false, way?: HomeWay): Promise<void> {
    const access = await this.newPassword(sensor, zigbee
      ? t("« {{name}} » et tous ses appareils sont coupés de Kiwibi jusqu'à ce que vous y recopiiez le nouveau mot de passe.", { name: sensor.name }) : undefined);
    if (!access) return;
    if (zigbee) await this.dialogs.open(HomeAccessDialog, { access, way, renewed: true });
    else await this.dialogs.open(SensorAccessDialog, { access, renewed: true });
  }

  /** Une adresse qui contient une clé, pour un appareil qui ne sait pas s'identifier. */
  async key(sensor: Pick<Sensor, 'id' | 'name' | 'keyed'>): Promise<void> {
    await this.dialogs.open(KeyDialog, { sensor });
    this.sensors.reload();
  }

  /** « warning » : ce qui s'arrête en attendant, si ce n'est pas un simple capteur. Null : abandonné. */
  async newPassword(sensor: Pick<Sensor, 'id' | 'name'>, warning?: string): Promise<SensorAccess | null> {
    let access: SensorAccess | null = null;
    await this.dialogs.confirm(
      t('Changer le mot de passe'),
      warning ?? t("« {{name}} » ne pourra plus envoyer ses messages avant d'avoir reçu le nouveau mot de passe.", { name: sensor.name }),
      t('Changer le mot de passe'),
      async () => { access = await firstValueFrom(this.http.post<SensorAccess>(`/api/sensors/${sensor.id}/password`, null)); },
    );
    return access;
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
      sensor.source ? t("Les messages de « {{name}} » sont effacés. Il reviendra s'il envoie encore : pour ne plus le voir, choisissez plutôt « Ignorer ce capteur ».", { name: sensor.name })
        : t("« {{name}} » ne pourra plus se connecter, et ses messages sont effacés. C'est définitif.", { name: sensor.name }),
      t('Supprimer'),
      () => firstValueFrom(this.http.delete(`/api/sensors/${sensor.id}`)),
    );
    if (sure) this.sensors.reload();
  }
}
