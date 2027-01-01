import { Component } from '@angular/core';
import { Band } from '@kiwibi/shared/band';
import { TranslatePipe } from '@ngx-translate/core';
import { AiSettings } from './ai-settings';
import { FleetSettings } from './fleet-settings';
import { SandboxSettings } from './sandbox-settings';
import { StatusSettings } from './status-settings';
import { WelcomeSettings } from './welcome-settings';

/** Les réglages communs à toute l'administration. La route et l'entrée du menu sont réservées aux super administrateurs. */
@Component({
  imports: [AiSettings, Band, FleetSettings, SandboxSettings, StatusSettings, TranslatePipe, WelcomeSettings],
  template: `
    <kiwibi-band [heading]="'@settings' | translate" [home]="'Administration' | translate" />
    <div class="kb-content">
      <kiwibi-welcome-settings />
      <kiwibi-fleet-settings />
      <kiwibi-ai-settings />
      <kiwibi-sandbox-settings />
      <kiwibi-status-settings />
    </div>
  `,
})
export class Settings {}
