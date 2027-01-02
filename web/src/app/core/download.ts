import { HttpClient } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { fileError } from './errors';

/** Fait enregistrer un fichier par le navigateur, sous ce nom. */
export function saveFile(content: Blob, name: string): void {
  const link = document.createElement('a');
  link.href = URL.createObjectURL(content);
  link.download = name;
  link.click();
  // Le navigateur a besoin de l'adresse le temps de commencer à enregistrer.
  setTimeout(() => URL.revokeObjectURL(link.href), 60_000);
}

/** Le nom donné au fichier par le serveur : « Content-Disposition: …; filename*=UTF-8''Kiwibi%20-… ». */
export function fileNameOf(header: string | null): string {
  const name = /filename\*=UTF-8''([^;]+)/i.exec(header ?? '')?.[1];
  return name ? decodeURIComponent(name) : 'kiwibi';
}

/** Demande un fichier au serveur et l'enregistre ; rend son nom. */
export async function fetchFile(http: HttpClient, address: string, body: unknown): Promise<string> {
  const answer = await firstValueFrom(http.post(address, body, { responseType: 'blob', observe: 'response' }))
    .catch(async (error) => { throw await fileError(error); });
  const name = fileNameOf(answer.headers.get('Content-Disposition'));
  saveFile(answer.body!, name);
  return name;
}
