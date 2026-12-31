import { chosenLanguage, signInLanguage } from './language';

describe('chosenLanguage', () => {
  it('garde le choix fait dans ce navigateur', () => {
    expect(chosenLanguage('en', ['fr-FR'])).toBe('en');
    expect(chosenLanguage('fr', ['en-US'])).toBe('fr');
  });

  it('suit sinon la langue du navigateur : le français s’il le demande, l’anglais pour toute autre', () => {
    expect(chosenLanguage(null, ['fr-CA', 'en'])).toBe('fr');
    expect(chosenLanguage(null, ['de-DE', 'fr'])).toBe('en');
    expect(chosenLanguage('xx', ['en-GB'])).toBe('en');
  });

  it('prend le français sans aucune indication', () => {
    expect(chosenLanguage(null, [])).toBe('fr');
  });
});

describe('signInLanguage', () => {
  beforeEach(() => localStorage.clear());

  it('fait gagner la langue choisie sur la page de connexion, une seule fois', () => {
    localStorage.setItem('kiwibi.language-picked', 'fr');
    expect(signInLanguage('en', 'fr')).toBe('fr');
    expect(localStorage.getItem('kiwibi.language-picked')).toBeNull();
  });

  it('n’enregistre rien quand le compte a déjà la langue choisie', () => {
    localStorage.setItem('kiwibi.language-picked', 'en');
    expect(signInLanguage('en', 'en')).toBeNull();
  });

  it('donne la langue de la page à un compte qui n’en a pas', () => {
    expect(signInLanguage(null, 'en')).toBe('en');
  });
});
