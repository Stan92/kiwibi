import { chosenPassword, newPasswordForm } from './new-password';

describe('mot de passe choisi', () => {
  const choose = (password: string, again = password) => {
    const form = newPasswordForm();
    form.setValue({ password, again });
    return () => chosenPassword(form);
  };

  it('suit la règle, et se saisit deux fois', () => {
    expect(choose('Motdepass1!')()).toBe('Motdepass1!');
    expect(choose('Motdepass1!', 'Motdepass1?')).toThrow('différents');
    expect(choose('Motdepass1!', '')).toThrow('différents');
  });

  it('dit tout ce qui manque', () => {
    expect(choose('')).toThrow('10 caractères, une minuscule, une majuscule, un chiffre, un caractère spécial');
    expect(choose('motdepasse1!')).toThrow('Il manque au mot de passe : une majuscule.');
    expect(choose('MOTDEPASSE1!')).toThrow(': une minuscule.');
    expect(choose('Motdepasse!!')).toThrow(': un chiffre.');
    expect(choose('Motdepasse12')).toThrow(': un caractère spécial.');
    expect(choose('Mdp1!')).toThrow(': 10 caractères.');
  });
});
