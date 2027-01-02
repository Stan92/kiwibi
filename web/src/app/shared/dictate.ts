import { TranslatePipe } from '@ngx-translate/core';
import { Component, DestroyRef, computed, inject, input, signal } from '@angular/core';
import { Assistant } from '../core/assistant';
import { Recognizer, newRecognizer, speechProblem } from '../core/speech';
import { locale } from '../core/locale';
import { mark } from '../core/translation';

/**
 * Dicter dans un champ. Rien n'est envoyé de lui-même : la personne relit, puis valide. Absent si le navigateur ne sait pas
 * écouter, ou si le compte a sa propre IA : certains navigateurs envoient la voix à leur éditeur, ce que ce compte ne veut pas.
 */
@Component({
  selector: 'kiwibi-dictate',
  imports: [TranslatePipe],
  host: { class: 'kb-dictate' },
  template: `
    @if (supported()) {
      <button
        type="button" class="btn btn-plain" [class.active]="listening()" [attr.aria-pressed]="listening()" [attr.aria-label]="'Dicter' | translate" [title]="'Dicter' | translate"
        [disabled]="disabled()" (click)="toggle()"
      ><i class="bi" [class]="listening() ? 'bi-mic-fill' : 'bi-mic'" aria-hidden="true"></i></button>
      <p class="small text-secondary mb-0" role="status">{{ listening() ? (speak | translate) : problem() }}</p>
    }
  `,
})
export class Dictate {
  readonly field = input.required<HTMLInputElement | HTMLTextAreaElement>();
  readonly assistant = input.required<Assistant>();
  readonly disabled = input(false);

  protected readonly speak = mark('Parlez, Kiwibi écrit…');
  private readonly able = !!newRecognizer();
  protected readonly supported = computed(() => this.able && this.assistant().mayDictate());
  protected readonly listening = signal(false);
  protected readonly problem = signal<string | null>(null);
  private current: Recognizer | null = null;

  constructor() {
    inject(DestroyRef).onDestroy(() => this.cancel());
  }

  /** Arrête d'écouter, sans rien écrire de plus : le texte vient de partir, ou le champ se ferme. */
  cancel(): void {
    const recognizer = this.current;
    this.finish();
    recognizer?.abort();
  }

  protected toggle(): void {
    // Arrêtée à la main, elle rend encore les derniers mots entendus.
    if (this.current) return this.current.stop();
    this.listen();
  }

  private listen(): void {
    const recognizer = newRecognizer()!;
    const field = this.field();
    const before = field.value.trimEnd();
    recognizer.lang = locale();
    recognizer.interimResults = true;
    recognizer.onresult = ({ results }) => {
      if (this.current !== recognizer) return;
      const heard = Array.from(results, (result) => result[0].transcript.trim()).join(' ');
      const text = [before, heard].filter(Boolean).join(' ');
      field.value = field.maxLength > 0 ? text.slice(0, field.maxLength) : text;
    };
    recognizer.onerror = ({ error }) => {
      if (this.current !== recognizer) return;
      this.finish();
      this.problem.set(speechProblem(error));
    };
    recognizer.onend = () => {
      if (this.current !== recognizer) return;
      this.finish();
      field.focus();
    };
    this.current = recognizer;
    this.problem.set(null);
    this.listening.set(true);
    try {
      recognizer.start();
    } catch {
      this.finish();
      this.problem.set(speechProblem(''));
    }
  }

  private finish(): void {
    this.current = null;
    this.listening.set(false);
  }
}
