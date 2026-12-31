import { Component, EnvironmentInjector, Injectable, computed, inject, input, runInInjectionContext, untracked } from '@angular/core';
import { Person } from '../core/models';
import { Session } from '../core/session';
import { PrivateImage, privateImage } from './private-image';

/** Les photos des personnes déjà lues : la même revient souvent dans une liste. Oubliées à la déconnexion. */
@Injectable({ providedIn: 'root' })
class Faces {
  private readonly session = inject(Session);
  private readonly injector = inject(EnvironmentInjector);
  private readonly images = new Map<string, PrivateImage>();

  get({ id, avatarAt }: Person): PrivateImage | null {
    if (!avatarAt) return null;
    // La date dans l'adresse : une nouvelle photo est relue aussitôt.
    const address = `/api/users/${id}/avatar?at=${encodeURIComponent(avatarAt)}`;
    let image = this.images.get(address);
    if (!image) {
      image = untracked(() => runInInjectionContext(this.injector, () => privateImage(() => (this.session.signedIn() ? address : undefined))));
      this.images.set(address, image);
    }
    return image;
  }
}

/** La photo d'une personne, ou ses initiales. À côté de son nom : elle ne dit rien de plus à un lecteur d'écran. */
@Component({
  selector: 'kiwibi-face',
  host: { class: 'kb-face', 'aria-hidden': 'true' },
  template: `
    @if (image()?.source(); as source) {
      <img [src]="source" alt="" />
    } @else {
      {{ initials() }}
    }
  `,
})
export class Face {
  private readonly faces = inject(Faces);
  readonly person = input.required<Person>();

  protected readonly image = computed(() => this.faces.get(this.person()));
  protected readonly initials = computed(() =>
    this.person()
      .displayName.split(/\s+/)
      .map((word) => [...word][0] ?? '')
      .filter((_, i, all) => i === 0 || i === all.length - 1)
      .join('')
      .toUpperCase(),
  );
}
