import { signal } from '@angular/core';
import type { HubConnection, IHttpConnectionOptions } from '@microsoft/signalr';

/**
 * Une liaison SignalR qui revient d'elle-même après une coupure. Chaque message « changed » est passé à
 * « onChanged », avec ses arguments ; une reprise l'appelle aussi, sans argument : des changements ont pu être manqués.
 */
export class LiveLink {
  private connection: HubConnection | null = null;
  private retry: ReturnType<typeof setTimeout> | undefined;
  private readonly handlers = new Map<string, (...args: unknown[]) => void>();

  private readonly started = signal(0);
  /** Augmente à chaque ouverture et reprise : ce qui a été poussé pendant une coupure est à relire. */
  readonly starts = this.started.asReadonly();

  private readonly connected = signal(true);
  /** Faux pendant une coupure qui dure : ce qui est affiché peut être ancien. */
  readonly online = this.connected.asReadonly();

  constructor(
    private readonly url: string,
    private readonly onChanged: (...args: unknown[]) => void,
    private readonly options: IHttpConnectionOptions = {},
  ) {}

  /** Un autre message que « changed » : le serveur pousse ce qu'il faut montrer. */
  on(name: string, handler: (...args: unknown[]) => void): void {
    this.handlers.set(name, handler);
    this.connection?.on(name, handler);
  }

  async open(): Promise<void> {
    // Chargé à part : la page de connexion n'en a pas besoin.
    const { HubConnectionBuilder, LogLevel } = await import('@microsoft/signalr');
    if (this.connection) return;
    const connection = new HubConnectionBuilder().withUrl(this.url, this.options).configureLogging(LogLevel.None).build();
    this.connection = connection;
    connection.on('changed', (...args: unknown[]) => this.onChanged(...args));
    for (const [name, handler] of this.handlers) connection.on(name, handler);
    // Aussi quand le serveur la ferme (jeton expiré…) : elle se rouvre alors d'elle-même.
    connection.onclose(() => this.startLater(connection, 1000));
    await this.start(connection, 1000);
  }

  async close(): Promise<void> {
    const connection = this.connection;
    this.connection = null;
    clearTimeout(this.retry);
    this.connected.set(true);
    await connection?.stop();
  }

  private async start(connection: HubConnection, delay: number): Promise<void> {
    try {
      await connection.start();
      this.connected.set(true);
      this.started.update((n) => n + 1);
      this.onChanged();
    } catch {
      this.startLater(connection, Math.min(delay * 2, 30_000));
    }
  }

  private startLater(connection: HubConnection, delay: number): void {
    if (this.connection !== connection) return;
    // Une reprise immédiate ne mérite pas d'inquiéter : seule une coupure qui dure est signalée.
    if (delay > 1000) this.connected.set(false);
    this.retry = setTimeout(() => void this.start(connection, delay), delay);
  }
}
