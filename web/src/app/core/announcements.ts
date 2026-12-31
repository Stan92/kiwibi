import { HttpClient } from '@angular/common/http';
import { Injectable, computed, effect, inject, signal, untracked } from '@angular/core';
import { Live } from './live';
import { readChoice, saveChoice } from './storage';
import { mark } from './translation';

export type AnnouncementKind = 'information' | 'maintenance' | 'incident';

/** `name` est une clé : à traduire là où elle s'affiche. */
export const announcementKinds: Record<AnnouncementKind, { name: string; icon: string }> = {
  information: { name: mark('Information'), icon: 'bi-info-circle' },
  maintenance: { name: mark('Maintenance'), icon: 'bi-tools' },
  incident: { name: mark('Incident'), icon: 'bi-exclamation-octagon' },
};

/** Une annonce de l'équipe de Kiwibi, telle que le serveur la montre. */
export interface AnnouncementView {
  id: string;
  kind: AnnouncementKind;
  text: string;
  endsAt: string;
  canHide: boolean;
  /** Change avec l'annonce : un bandeau masqué revient quand elle change. */
  version: string;
}

const hiddenChoice = 'announcement.hidden';

/**
 * L'annonce du moment. Le serveur la pousse par la liaison en direct dès qu'elle change ; la page ne la demande
 * qu'à son ouverture et après une coupure de la liaison (elle a pu changer entre-temps).
 */
@Injectable({ providedIn: 'root' })
export class Announcements {
  private readonly http = inject(HttpClient);
  private readonly live = inject(Live);
  private readonly shown = signal<AnnouncementView | null>(null);
  private readonly hidden = signal(readChoice(hiddenChoice));
  private ending: ReturnType<typeof setTimeout> | undefined;

  readonly current = computed(() => {
    const announcement = this.shown();
    return announcement && !(announcement.canHide && announcement.version === this.hidden()) ? announcement : null;
  });

  constructor() {
    this.live.on('announcement', (announcement) => this.show((announcement as AnnouncementView | null) ?? null));
    effect(() => {
      this.live.starts();
      untracked(() => this.load());
    });
  }

  /** Jusqu'à ce que l'annonce change. Une annonce d'incident ne se masque pas. */
  hide(): void {
    const announcement = this.shown();
    if (!announcement?.canHide) return;
    saveChoice(hiddenChoice, announcement.version);
    this.hidden.set(announcement.version);
  }

  /** Elle disparaît d'elle-même à sa fin : les pages d'entrée n'ont pas de liaison en direct. */
  private show(announcement: AnnouncementView | null): void {
    clearTimeout(this.ending);
    this.shown.set(announcement);
    if (announcement) this.ending = setTimeout(() => this.shown.set(null), Math.max(0, Date.parse(announcement.endsAt) - Date.now()));
  }

  private load(): void {
    this.http.get<AnnouncementView | null>('/api/announcement').subscribe({
      next: (announcement) => this.show(announcement ?? null),
      error: () => undefined,   // sans annonce, la page reste utilisable
    });
  }
}
