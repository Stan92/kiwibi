import { Injectable, inject } from '@angular/core';
import { Router } from '@angular/router';
import { Compatible, Spoken } from '../../core/compatible';
import { Homes } from '../../core/homes';
import { MachineBoxes } from '../../core/machines';
import { Sensors } from '../../core/sensors';
import { Dialogs } from '../../shared/dialogs';
import { SensorActions } from '../sensors/sensor-actions';
import { PairingDialog } from './pairing-dialog';

/** Ce qui vient d'être ajouté, pour que la page se relise. */
export type Added = 'sensor' | 'device' | null;

/** Mener un appareil du catalogue, ou un inconnu, jusqu'au bon endroit, avec ce que l'on sait déjà de lui. */
@Injectable({ providedIn: 'root' })
export class CompatibleActions {
  private readonly router = inject(Router);
  private readonly dialogs = inject(Dialogs);
  private readonly homes = inject(Homes);
  private readonly boxes = inject(MachineBoxes);
  private readonly sensors = inject(Sensors);
  private readonly sensorActions = inject(SensorActions);

  /** Le matériel intermédiaire est déjà là : rien d'autre à installer que l'appareil lui-même. */
  ready(device: Compatible): boolean {
    return device.entry === 'zigbee' ? this.linked() : device.entry === 'machine' && !!this.boxes.all()?.length;
  }

  /** Tout ce qui demande encore du matériel, ou ne marche pas, passe par sa fiche : elle dit quoi, et pourquoi. */
  async add(device: Compatible): Promise<Added> {
    if (this.ready(device) || (this.sensors.open() && (device.entry === 'plug' || device.entry === 'sensor')))
      return this.start(device.entry === 'plug' ? 'sensor' : device.entry as Spoken, device);
    await this.show(device);
    return null;
  }

  show(device: Compatible): Promise<boolean> {
    return this.router.navigate(['/help/device'], { queryParams: { id: device.id } });
  }

  /** Découvrir un appareil d'après ce qu'il parle. */
  async start(way: Spoken, device?: Compatible): Promise<Added> {
    if (way === 'zigbee' && this.linked()) {
      const { home } = await this.dialogs.open(PairingDialog, {});
      return home && (await this.sensorActions.admitThings(home)) ? 'device' : null;
    }
    if (way === 'sensor' && this.sensors.open()) return (await this.sensorActions.add(device?.name)) ? 'sensor' : null;
    if (way === 'machine' && this.boxes.all()?.length)
      await this.router.navigate(['/machines/new'], { queryParams: device ? { model: device.id.split('|')[1], called: device.model } : {} });
    else await this.router.navigate(['/help', way]);
    return null;
  }

  private linked(): boolean {
    return !!this.homes.all()?.some((home) => home.listed);
  }
}
