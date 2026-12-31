import { Trash } from '../../core/trash';
import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Device, DeviceKey } from '../../core/models';
import { Park } from '../../core/park';
import { Dialogs } from '../../shared/dialogs';
import { PasswordDialog } from '../../shared/password-dialog';
import { CardSwapDialog } from './card-swap';
import { DeviceDialog, KeyDialog } from './device-dialogs';
import { t } from '../../core/translation';

/** Ce qu'on peut faire d'un appareil, depuis la liste ou depuis sa page. Rend vrai si c'est fait. */
@Injectable({ providedIn: 'root' })
export class DeviceActions {
  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);
  private readonly trash = inject(Trash);
  private readonly park = inject(Park);

  async edit(device: Device | null): Promise<boolean> {
    const dialog = await this.dialogs.open(DeviceDialog, { device }, true);
    if (!dialog.done) return false;
    this.park.reload();
    if (dialog.key) await this.showKey(dialog.key, t('ce nouvel appareil'));
    return true;
  }

  /** `firstLink` : depuis les premiers pas, pour une carte jamais vue, qui n'a rien à perdre. */
  async renewKey(device: Device, firstLink = false): Promise<boolean> {
    let key: DeviceKey | null = null;
    const [heading, text] = device.linked && !firstLink
      ? [t('Changer la clé'), t("« {{name}} » ne pourra plus se connecter avant d'avoir reçu la nouvelle clé dans son programme.", { name: device.name })]
      : [t('Relier une carte'), t('Une nouvelle clé est créée pour « {{name}} » : elle sera à donner à la carte.', { name: device.name })];
    await this.dialogs.confirm(heading, text, heading, async () => {
      key = await firstValueFrom(this.http.post<DeviceKey>(`/api/devices/${device.id}/key`, null));
    });
    if (!key) return false;
    this.park.reload();
    await this.showKey(key, t('« {{name}} »', { name: device.name }));
    return true;
  }

  /** Une autre carte à la place de celle-ci : l'appareil et tout ce qui s'en sert restent. */
  async replaceCard(device: Device): Promise<boolean> {
    const dialog = await this.dialogs.open(CardSwapDialog, { device });
    if (!dialog.key) return false;
    this.park.reload();
    await this.showKey(dialog.key, t('« {{name}} »', { name: device.name }));
    return true;
  }

  /** Coupe la carte de Kiwibi, en gardant l'appareil et son historique. Le mot de passe est redemandé. */
  async unlink(device: Device): Promise<boolean> {
    const dialog = await this.dialogs.open(PasswordDialog, {
      heading: t('Délier la carte'), label: t('Délier'), danger: true,
      text: t("La carte de « {{name}} » ne pourra plus se connecter à Kiwibi. L'appareil et son historique restent ici ; pour la relier de nouveau, il faudra lui donner une nouvelle clé.", { name: device.name }),
      action: (password) => firstValueFrom(this.http.post(`/api/devices/${device.id}/unlink`, { password })),
    });
    if (dialog.done) this.park.reload();
    return dialog.done;
  }

  remove(device: Device): Promise<boolean> {
    return this.trash.put({
      kind: 'device', id: device.id, name: device.name,
      heading: t('Mettre un appareil à la corbeille'),
      text: t("« {{name}} » disparaît de Kiwibi et sa carte est coupée. Il reviendra avec ses mesures, ses événements et ses photos, et sa carte se reconnectera sans nouvelle clé.", { name: device.name }),
      url: `/api/devices/${device.id}`,
      after: () => this.park.reload(),
    });
  }

  private showKey(key: DeviceKey, name: string): Promise<KeyDialog> {
    return this.dialogs.open(KeyDialog, { key, name });
  }
}
