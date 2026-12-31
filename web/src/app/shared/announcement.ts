import { Component, inject, input } from '@angular/core';
import { Announcements } from '../core/announcements';
import { AnnouncementBanner } from './announcement-banner';

/** L'annonce du moment, s'il y en a une, en haut de la page. */
@Component({
  selector: 'kiwibi-announcement',
  imports: [AnnouncementBanner],
  template: `
    @if (announcements.current(); as announcement) {
      <kiwibi-announcement-banner [announcement]="announcement" [framed]="framed()" (hide)="announcements.hide()" />
    }
  `,
})
export class Announcement {
  readonly framed = input(false);
  protected readonly announcements = inject(Announcements);
}
