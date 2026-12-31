import { HttpErrorResponse } from '@angular/common/http';
import { errorMessage, fileError } from './errors';

describe('refus reçu à la place d\'un fichier', () => {
  const refusal = (body: string) => new HttpErrorResponse({ status: 400, error: new Blob([body]) });

  it('redonne l\'explication du serveur', async () => {
    const error = await fileError(refusal('{"detail":"Le mot de passe actuel n\'est pas le bon."}'));
    expect(errorMessage(error)).toBe("Le mot de passe actuel n'est pas le bon.");
  });

  it('laisse intacte une erreur qu\'il ne sait pas lire', async () => {
    const unreadable = refusal('<html>');
    expect(await fileError(unreadable)).toBe(unreadable);
    const down = new HttpErrorResponse({ status: 0 });
    expect(errorMessage(await fileError(down))).toBe('Le serveur ne répond pas. Réessayez dans un instant.');
  });
});
